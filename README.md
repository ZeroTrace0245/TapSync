# TapSync

**Event access control and crowd safety for Windows 11.**

TapSync runs the doors of an event. Attendees wear NFC wristbands, and every tap at a gate is checked against the zone's rules. TapSync shows where people are on a live floor plan, warns you before a zone fills up, and gives you an emergency roll call of everyone inside. Several PCs at the venue can share one copy of the data through a venue server on the local network. No internet is needed.

It's a native WinUI 3 app (Windows App SDK, .NET 10) with Mica and Acrylic, light and dark themes, and a guided tour on first run.

> **Status:** working prototype. You can try everything without hardware: the app starts with a sample event, and a simulator stands in for the gate readers. On a single PC, data is kept in memory and resets when the app closes. A hosted venue server saves its data to disk.

---

## What it does

### Live Heatmap
- The venue's zones on a floor plan, coloured from green to red by how full they are. Drag and resize zones, and put a picture of your real floor plan underneath.
- **Crowd alerts** when a zone is filling fast, nearly full or full, with an optional beep.
- **"Full in about N minutes"** predictions, worked out from the last few minutes of taps.
- **Hold entries** for a zone: its gates turn new arrivals away until you resume, and people inside can still leave.
- **Movement arrows** showing how many people moved between zones in the last 10 minutes.
- **Gate health:** a warning when a gate has had no taps for a set time while other gates are busy, because its reader may be unplugged. The gate also turns amber on the plan.
- **Replay:** under History → Replay the day, drag back through the day and watch the plan fill and empty, or play it back at 10×, 60× or 300×.
- **Peak report:** History → Export peak report saves a CSV with each zone's busiest moment, entries, people turned away and average stay.
- **Wall display:** a full-screen view for a big screen in the control room. It uses a second monitor if there is one.
- **Simulator and demo crowd** to try it all without readers.

### Safety
- **Evacuation mode:** one button on **Emergency Roll Call** starts an evacuation, with an optional message such as "use the east exits".
  - Every zone stops letting people in. People can still tap out.
  - Roll call starts again with everyone inside marked unaccounted, and switches to high-contrast mode.
  - A red banner appears on every synced device and the wall display. It shows the message, the time since it started, how many people are still unaccounted for, and how many have tapped out.
  - Ending the evacuation reopens only the zones it closed. Zones you had already put on hold stay on hold.
- **Find a person:** search by name, email or wristband code to see:
  - which zone they're in now, or whether they've left or not arrived;
  - their last tap;
  - every gate they've been through today;
  - their roll call status, which you can mark there.
- **Alerts to phones:** in **Settings → Alerts to phones**, send alerts to a Microsoft Teams, Slack or Discord channel, any webhook, or email.
  - **What can be sent:** an evacuation starting or ending, a zone nearly full or full, a zone filling fast, and a gate gone quiet.
  - **Repeats:** the same alert isn't sent again within 10 minutes.
  - **Checking a channel:** **Send test** tries a channel, and the section lists recent sends, including failures and why they failed.
  - **Which PC sends:** when devices share a venue server, only the PC hosting it sends, so each alert arrives once.
  - **Secrets:** webhook addresses and the email password are encrypted for your Windows account (DPAPI). Webhooks must use `https://`.

### Running the event
| Page | What it's for |
|------|---------------|
| **Dashboard** | Check-ins, capacity and recent gate activity at a glance. |
| **Event Administration** | Event name, dates, venue and capacity; staff accounts and roles. |
| **Registration** | Attendee list with search and filters; CSV import and export (opens in Excel). |
| **NFC Credentials** | Encode, verify, revoke and replace a wristband, with each attendee's credential history. |
| **Access Rules** | Zones, their gates, who may enter, opening hours, occupancy limits and re-entry. Includes a "would this person get in?" tester. |
| **Emergency Roll Call** | Everyone inside, grouped by zone, to mark as accounted for or missing. Starts and ends evacuations. |
| **Find a person** | Where someone is, where they've been today and when they last tapped. |
| **Browser** | A built-in browser with tabs (WebView2), with quick links to the TapSync Shop. |
| **Settings** | Theme and background, the getting-started guide, venue server, gate readers, alerts to phones, browser. |

### Several devices: the venue server
Every TapSync PC at the event can share one copy of the data. In **Settings → Venue server** choose:

- **Off:** this PC works on its own.
- **Host the venue server on this PC:** starts the server inside the app. Settings shows the address and **venue key** for other devices, the connected devices and the data folder. You can change the port and create a new key.
- **Connect to a venue server:** enter the host's address and venue key.

How sync behaves:
- **The server decides gate taps,** so two gates can't both let in the last person a zone has room for.
- **Changes appear on every device within a second.**
- **Lost connection:** a device that loses the connection keeps working and shows "Offline, saving changes". When it reconnects, it sends what it did and takes the server's copy.
- **Same record edited twice:** if two devices edit the same record, the last change wins.
- **Floor plan layouts** are saved per device.

The title bar shows the sync state, such as "Hosting venue server · 2 devices", "In sync" or "Offline".

For a PC that should only run the server, such as a mini-PC in a cupboard, there's a standalone program:

```powershell
dotnet run --project TapSync.VenueServer
```

It prints its addresses and venue key, and serves a status page at `http://<address>:5180/`. Port, data folder and key can be set in `TapSync.VenueServer/appsettings.json` (`Venue:Port`, `Venue:DataFolder`, `Venue:Key`).

> The first time a PC hosts, Windows asks whether to allow TapSync through the firewall. Choose **private networks**. Traffic between devices is **not encrypted**. The venue key keeps other people on the network out, but only use it on a network you trust.

### Real NFC readers
In **Settings → Gate readers**, switch on **Use USB NFC readers**.

- **Which readers work:** any reader that works with Windows' smart card service (PC/SC), such as the ACR122U or ACR1252U, is listed when you plug it in.
- **Assigning gates:** pick which gate each reader stands at, or mark it as an exit.
- **What a tap does:** a wristband held to the reader becomes a gate tap, the same way the simulator's taps do, so the heatmap, alerts, sync and reports all work unchanged.
- **Matching wristbands to attendees:** a wristband is matched to an attendee when their credential code is the wristband's chip ID, with or without `NFC-` in front. Settings shows the chip ID of the last wristband read.

---

## Getting started

### You need
- Windows 10 version 1809 (build 17763) or later. Windows 11 is recommended for Mica.
- The .NET 10 SDK, and Visual Studio with the **WinUI application development** workload if you want to build the MSIX package or debug from the IDE.

### Run it
Open `TapSync.slnx` in Visual Studio, set **TapSync (Package)** as the startup project, choose **x64**, and press F5.

From the command line:

```powershell
dotnet build TapSync/TapSync.csproj -p:Platform=x64
```

### Try it in two minutes
1. Open **Live Heatmap** and click **Simulate gate taps**. A demo crowd of 260 people is added on first use.
2. Watch zones fill, alerts appear and arrows show movement. Click a zone to see who's inside or to hold entries.
3. After a minute or two, open **History → Replay the day** and drag the slider back.
4. Open **History → Export peak report** to get the CSV.
5. On **Emergency Roll Call**, click **Start evacuation**, then try **Find a person**. End it from the red banner.
6. To try sync on one PC, see *Testing two copies on one PC* below.

### Where things are saved
Settings, floor plan pictures and zone layouts are saved in `%LocalAppData%\TapSync`. A hosted venue server keeps its data in `venue.json` inside its own data folder, which Settings → Venue server shows.

Set the `TAPSYNC_DATA_DIR` environment variable to use a different folder. This is handy for running a second copy side by side.

---

## Projects in the solution

| Project | What it is |
|---------|-----------|
| **TapSync** | The WinUI 3 desktop app. |
| **TapSync (Package)** | MSIX packaging for the app. |
| **TapSync.Core** | Shared models (`Event`, `Attendee`, `Credential`, `Zone`, `AccessLog`…), `VenueData` (the data and access rules), `VenueHistory` (replay and reports) and the sync types. Used by both the app and the server. |
| **TapSync.Server** | The venue server: ASP.NET Core with a SignalR hub at `/sync`. The app hosts it in-process when you choose "Host". |
| **TapSync.VenueServer** | A small console program that runs the venue server on its own. |
| **TapSync.Shop** | A local demo of the TapSync hardware shop (Razor Pages, SQLite, optional Google sign-in). Not deployed. See [TapSync.Shop/README.md](TapSync.Shop/README.md). |

```
TapSync/
├── TapSync/                  WinUI 3 app
│   ├── Views/                Pages, settings sections, wall display window
│   └── Services/             Settings, sync, simulator, crowd watch, NFC readers, CSV, browser
├── TapSync.Core/
│   ├── Models/               Data models
│   ├── Services/             VenueData, VenueHistory
│   └── Sync/                 SyncDelta, IVenueRemote, JSON context
├── TapSync.Server/           VenueServer, VenueHost, VenueHub
├── TapSync.VenueServer/      Standalone server program
├── TapSync.Shop/             Hardware shop demo
└── Tools/make-icons.ps1      Regenerates the app icons
```

### How a gate tap flows
```
NFC reader / simulator
  └─▶ VenueData.RecordGateTap(attendee, zone, gate)
        ├─ checks the zone's rules (category, opening hours, limit, on hold)
        ├─ moves the attendee and writes an AccessLog (with from/to zone)
        └─ raises GateTapped ─▶ heatmap, alerts, gate health, live feed
```
When connected to a venue server, `RecordGateTap` sends the tap to the server instead. The server decides, and every device receives the result through `GateTapped`.

---

## Testing two copies on one PC

Run one copy as the host and a second as a device. Give each its own data folder:

```powershell
$env:TAPSYNC_DATA_DIR = "$env:TEMP\TapSyncA"; Start-Process ".\TapSync.exe"
```

```powershell
$env:TAPSYNC_DATA_DIR = "$env:TEMP\TapSyncB"; Start-Process ".\TapSync.exe"
```

Set the first to **Host** and the second to **Connect** at `127.0.0.1:5180` with the host's venue key.

---

## Known limits
- **Data on a single PC:** a standalone PC keeps event data in memory and starts from the sample event each time. Use a venue server to keep data.
- **Replay before a demo crowd:** replay and reports are built from gate taps, so people added without a tap (the demo crowd, manual check-ins) count as present from the start. Holds aren't part of the replay.
- **Peak report format:** the report is CSV only; there's no PDF yet.
- **Linking wristbands:** the app can't yet link a wristband to an attendee by tapping it at a desk reader. For now, set the credential code to the chip ID.
- **Sync encryption:** traffic between devices is not encrypted.
- **Alerts:**
  - Alerts are sent from the PC itself, so it needs internet access.
  - Email needs an SMTP server; for Gmail or Outlook.com use an app password.
  - Text messages and push notifications go through Teams, Slack or Discord on the phone, or through an email-to-SMS gateway.
- **Trimming:** it's off for Release builds, because the in-app ASP.NET Core server doesn't support it.

## License
MIT. See [LICENSE.txt](LICENSE.txt).
