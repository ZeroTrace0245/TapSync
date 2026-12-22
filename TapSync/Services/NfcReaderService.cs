using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.UI.Dispatching;
using TapSync.Models;

namespace TapSync.Services
{
    /// <summary>What happened to the last wristband a reader saw, for the Settings page.</summary>
    public sealed record ReaderRead(DateTime Time, string Reader, string CardId, string Result, bool Ok);

    /// <summary>
    /// Listens to USB NFC readers through Windows' smart card service (PC/SC), which most desktop
    /// NFC readers support. Each reader is assigned to a gate in Settings. When a wristband is
    /// held to it, its chip ID is looked up as a credential and turned into a gate tap through
    /// <see cref="VenueData.RecordGateTap"/>, exactly as the simulator does, so the heatmap,
    /// alerts, sync and reports all work the same for real readers.
    /// </summary>
    public sealed class NfcReaderService
    {
        /// <summary>Assignment value for a reader at a way out of the venue.</summary>
        public const string ExitGate = "@exit";

        private static NfcReaderService? _instance;

        /// <summary>Create it from the UI thread: reads are handed over to that thread.</summary>
        public static NfcReaderService Instance => _instance ??= new NfcReaderService();

        private readonly VenueData _data = VenueData.GetInstance();
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
        private readonly object _lock = new();
        private Thread? _thread;
        private volatile bool _running;
        private IntPtr _context;

        public IReadOnlyList<string> Readers { get; private set; } = Array.Empty<string>();
        public string StatusText { get; private set; } = "Off";
        public ReaderRead? LastRead { get; private set; }
        public bool IsRunning => _running;

        /// <summary>Raised on the UI thread when readers come or go, or the status changes.</summary>
        public event EventHandler? StateChanged;

        /// <summary>Raised on the UI thread for every wristband read, used or not.</summary>
        public event EventHandler<ReaderRead>? CardRead;

        private NfcReaderService() { }

        /// <summary>Starts or stops listening to match the setting.</summary>
        public void ApplySettings()
        {
            if (_settings.Current.NfcReadersEnabled) Start();
            else Stop();
        }

        public void Start()
        {
            lock (_lock)
            {
                if (_running) return;
                _running = true;
                _thread = new Thread(Listen) { IsBackground = true, Name = "NFC readers" };
                _thread.Start();
            }
            SetStatus("Looking for readers…", Array.Empty<string>());
        }

        public void Stop()
        {
            lock (_lock)
            {
                if (!_running) return;
                _running = false;
                // Wakes SCardGetStatusChange so the thread notices straight away.
                if (_context != IntPtr.Zero) SCardCancel(_context);
            }
            SetStatus("Off", Array.Empty<string>());
        }

        // ------------------------------------------------------------ Listening (background thread)

        private void Listen()
        {
            while (_running)
            {
                int rc = SCardEstablishContext(SCARD_SCOPE_USER, IntPtr.Zero, IntPtr.Zero, out var context);
                if (rc != SCARD_S_SUCCESS)
                {
                    SetStatus(rc == SCARD_E_NO_SERVICE
                        ? "Waiting for a reader. Windows starts its smart card service when one is plugged in."
                        : $"Windows' smart card service isn't available ({ErrorText(rc)}).", Array.Empty<string>());
                    Sleep(3000);
                    continue;
                }

                lock (_lock) _context = context;
                try
                {
                    Watch(context);
                }
                catch (Exception ex)
                {
                    SetStatus($"Reader error: {ex.Message}", Array.Empty<string>());
                    Sleep(2000);
                }
                finally
                {
                    lock (_lock) _context = IntPtr.Zero;
                    SCardReleaseContext(context);
                }
            }
        }

        /// <summary>
        /// Waits for cards to appear on any reader, and for readers to be plugged in or out,
        /// until something goes wrong with the context or listening is stopped.
        /// </summary>
        private void Watch(IntPtr context)
        {
            var known = new Dictionary<string, uint>(); // reader → last state we saw
            var readers = ListReaders(context);
            SetReaderStatus(readers);

            while (_running)
            {
                // The special "PnP" entry wakes us when a reader is plugged in or out.
                var states = readers.Select(r => new SCARD_READERSTATE
                {
                    szReader = r,
                    rgbAtr = new byte[36],
                    dwCurrentState = known.TryGetValue(r, out var s) ? s : SCARD_STATE_UNAWARE
                }).Append(new SCARD_READERSTATE
                {
                    szReader = PnpNotification,
                    rgbAtr = new byte[36],
                    dwCurrentState = (uint)readers.Count << 16
                }).ToArray();

                int rc = SCardGetStatusChange(context, 1000, states, states.Length);
                if (!_running || rc == SCARD_E_CANCELLED) return;
                if (rc == SCARD_E_TIMEOUT) continue;
                if (rc == SCARD_E_NO_READERS_AVAILABLE || rc == SCARD_E_SERVICE_STOPPED || rc == SCARD_E_NO_SERVICE)
                {
                    // The last reader went away and the service stopped: start over.
                    SetReaderStatus(new List<string>());
                    Sleep(1000);
                    return;
                }
                if (rc != SCARD_S_SUCCESS) throw new InvalidOperationException(ErrorText(rc));

                bool readersChanged = false;
                foreach (var state in states)
                {
                    if (state.szReader == PnpNotification)
                    {
                        if ((state.dwEventState & SCARD_STATE_CHANGED) != 0) readersChanged = true;
                        continue;
                    }

                    uint before = known.TryGetValue(state.szReader, out var b) ? b : SCARD_STATE_UNAWARE;
                    uint now = state.dwEventState & ~SCARD_STATE_CHANGED;
                    known[state.szReader] = now;

                    bool wasPresent = (before & SCARD_STATE_PRESENT) != 0;
                    bool isPresent = (now & SCARD_STATE_PRESENT) != 0;
                    if ((now & (SCARD_STATE_UNAVAILABLE | SCARD_STATE_IGNORE)) != 0) readersChanged = true;

                    // A card that was already there when we started isn't a new tap.
                    if (isPresent && !wasPresent && before != SCARD_STATE_UNAWARE)
                    {
                        var id = ReadCardId(context, state.szReader);
                        var reader = state.szReader;
                        _ui.TryEnqueue(() => HandleRead(reader, id));
                    }
                }

                if (readersChanged)
                {
                    readers = ListReaders(context);
                    foreach (var gone in known.Keys.Except(readers).ToList()) known.Remove(gone);
                    SetReaderStatus(readers);
                }
            }
        }

        /// <summary>The chip's ID as hex, using the standard PC/SC "get data" command. Null if it couldn't be read.</summary>
        private static string? ReadCardId(IntPtr context, string reader)
        {
            int rc = SCardConnect(context, reader, SCARD_SHARE_SHARED, SCARD_PROTOCOL_T0 | SCARD_PROTOCOL_T1, out var card, out var protocol);
            if (rc != SCARD_S_SUCCESS) return null;
            try
            {
                byte[] getUid = { 0xFF, 0xCA, 0x00, 0x00, 0x00 };
                var response = new byte[258];
                int length = response.Length;
                var pci = protocol == SCARD_PROTOCOL_T0 ? T0Pci : T1Pci;
                rc = SCardTransmit(card, ref pci, getUid, getUid.Length, IntPtr.Zero, response, ref length);
                if (rc != SCARD_S_SUCCESS || length < 2 || response[length - 2] != 0x90 || response[length - 1] != 0x00) return null;
                return Convert.ToHexString(response, 0, length - 2);
            }
            finally
            {
                SCardDisconnect(card, SCARD_LEAVE_CARD);
            }
        }

        private static List<string> ListReaders(IntPtr context)
        {
            int length = 0;
            int rc = SCardListReaders(context, null, null, ref length);
            if (rc != SCARD_S_SUCCESS || length <= 0) return new List<string>();
            var buffer = new char[length];
            rc = SCardListReaders(context, null, buffer, ref length);
            if (rc != SCARD_S_SUCCESS) return new List<string>();
            return new string(buffer, 0, length).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        private void Sleep(int ms)
        {
            for (int waited = 0; waited < ms && _running; waited += 100) Thread.Sleep(100);
        }

        private void SetReaderStatus(List<string> readers)
        {
            SetStatus(readers.Count switch
            {
                0 => "No readers plugged in. Plug in a USB NFC reader and it appears here.",
                1 => "1 reader connected.",
                _ => $"{readers.Count} readers connected."
            }, readers);
        }

        private void SetStatus(string text, IReadOnlyList<string> readers)
        {
            _ui.TryEnqueue(() =>
            {
                bool changed = StatusText != text || !Readers.SequenceEqual(readers);
                StatusText = _running || text == "Off" ? text : "Off";
                Readers = _running ? readers.ToList() : Array.Empty<string>();
                if (changed) StateChanged?.Invoke(this, EventArgs.Empty);
            });
        }

        // ------------------------------------------------------------ Turning a read into a tap (UI thread)

        private void HandleRead(string reader, string? cardId)
        {
            var read = Resolve(reader, cardId);
            LastRead = read;
            CardRead?.Invoke(this, read);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private ReaderRead Resolve(string reader, string? cardId)
        {
            var now = DateTime.Now;
            if (cardId == null) return new ReaderRead(now, reader, "?", "Couldn't read that wristband. Hold it still on the reader.", false);

            var attendee = FindAttendee(cardId, out var problem);
            if (attendee == null) return new ReaderRead(now, reader, cardId, problem, false);

            if (!_settings.Current.ReaderGates.TryGetValue(reader, out var gate) || string.IsNullOrEmpty(gate))
            {
                return new ReaderRead(now, reader, cardId, $"{attendee.FullName}, but this reader isn't assigned to a gate yet.", false);
            }

            if (gate == ExitGate)
            {
                if (attendee.CheckInStatus != "CheckedIn")
                {
                    return new ReaderRead(now, reader, cardId, $"{attendee.FullName} isn't inside, so there's nothing to tap out of.", false);
                }
                _data.RecordExit(attendee, ExitName(reader));
                return new ReaderRead(now, reader, cardId, $"{attendee.FullName} left the venue.", true);
            }

            var zone = _data.GetZones().FirstOrDefault(z => z.Gates.Contains(gate) || $"{z.Name} Gate" == gate);
            if (zone == null)
            {
                return new ReaderRead(now, reader, cardId, $"The gate \"{gate}\" no longer belongs to any zone. Pick its gate again in Settings.", false);
            }

            var tap = _data.RecordGateTap(attendee, zone, gate);
            return tap.Kind == GateTapKind.Denied
                ? new ReaderRead(now, reader, cardId, $"{attendee.FullName} turned away at {gate}: {tap.Reason}", false)
                : new ReaderRead(now, reader, cardId, $"{attendee.FullName} into {zone.Name} at {gate}.", true);
        }

        /// <summary>
        /// A wristband's chip ID is matched against credential codes, with or without the "NFC-"
        /// prefix, so a credential can be linked to a wristband by setting its code to the chip ID.
        /// </summary>
        private Attendee? FindAttendee(string cardId, out string problem)
        {
            foreach (var code in new[] { cardId, "NFC-" + cardId })
            {
                if (_data.GetCredentialByCode(code) == null) continue;
                var (valid, attendee, message) = _data.VerifyCredential(code);
                if (valid && attendee != null)
                {
                    problem = "";
                    return attendee;
                }
                problem = message;
                return null;
            }
            problem = "This wristband isn't linked to anyone.";
            return null;
        }

        public static string ExitName(string reader) => $"Exit ({ShortName(reader)})";

        /// <summary>Reader names are long ("ACS ACR122U PICC Interface 0"); keep them readable.</summary>
        public static string ShortName(string reader) => reader.Length > 40 ? reader[..40] + "…" : reader;

        private static string ErrorText(int code) => $"0x{code:X8}";

        // ------------------------------------------------------------ winscard.dll

        private const uint SCARD_SCOPE_USER = 0;
        private const uint SCARD_SHARE_SHARED = 2;
        private const uint SCARD_PROTOCOL_T0 = 1;
        private const uint SCARD_PROTOCOL_T1 = 2;
        private const uint SCARD_LEAVE_CARD = 0;
        private const uint SCARD_STATE_UNAWARE = 0x0000;
        private const uint SCARD_STATE_IGNORE = 0x0001;
        private const uint SCARD_STATE_CHANGED = 0x0002;
        private const uint SCARD_STATE_UNAVAILABLE = 0x0008;
        private const uint SCARD_STATE_PRESENT = 0x0020;
        private const int SCARD_S_SUCCESS = 0;
        private const int SCARD_E_CANCELLED = unchecked((int)0x80100002);
        private const int SCARD_E_TIMEOUT = unchecked((int)0x8010000A);
        private const int SCARD_E_NO_SERVICE = unchecked((int)0x8010001D);
        private const int SCARD_E_SERVICE_STOPPED = unchecked((int)0x8010001E);
        private const int SCARD_E_NO_READERS_AVAILABLE = unchecked((int)0x8010002E);
        private const string PnpNotification = @"\\?PnP?\Notification";

        [StructLayout(LayoutKind.Sequential)]
        private struct SCARD_IO_REQUEST
        {
            public uint dwProtocol;
            public uint cbPciLength;
        }

        private static readonly SCARD_IO_REQUEST T0Pci = new() { dwProtocol = SCARD_PROTOCOL_T0, cbPciLength = 8 };
        private static readonly SCARD_IO_REQUEST T1Pci = new() { dwProtocol = SCARD_PROTOCOL_T1, cbPciLength = 8 };

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SCARD_READERSTATE
        {
            public string szReader;
            public IntPtr pvUserData;
            public uint dwCurrentState;
            public uint dwEventState;
            public uint cbAtr;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 36)]
            public byte[] rgbAtr;
        }

        [DllImport("winscard.dll")]
        private static extern int SCardEstablishContext(uint scope, IntPtr reserved1, IntPtr reserved2, out IntPtr context);

        [DllImport("winscard.dll")]
        private static extern int SCardReleaseContext(IntPtr context);

        [DllImport("winscard.dll")]
        private static extern int SCardCancel(IntPtr context);

        [DllImport("winscard.dll", EntryPoint = "SCardListReadersW", CharSet = CharSet.Unicode)]
        private static extern int SCardListReaders(IntPtr context, string? groups, char[]? readers, ref int length);

        [DllImport("winscard.dll", EntryPoint = "SCardGetStatusChangeW", CharSet = CharSet.Unicode)]
        private static extern int SCardGetStatusChange(IntPtr context, uint timeout, [In, Out] SCARD_READERSTATE[] states, int count);

        [DllImport("winscard.dll", EntryPoint = "SCardConnectW", CharSet = CharSet.Unicode)]
        private static extern int SCardConnect(IntPtr context, string reader, uint shareMode, uint protocols, out IntPtr card, out uint activeProtocol);

        [DllImport("winscard.dll")]
        private static extern int SCardDisconnect(IntPtr card, uint disposition);

        [DllImport("winscard.dll")]
        private static extern int SCardTransmit(IntPtr card, ref SCARD_IO_REQUEST sendPci, byte[] sendBuffer, int sendLength,
                                                IntPtr receivePci, byte[] receiveBuffer, ref int receiveLength);
    }
}
