namespace TapSync.Sync
{
    /// <summary>The app's link to a venue server, as the data layer sees it.</summary>
    public interface IVenueRemote
    {
        bool IsConnected { get; }

        /// <summary>Ask the server to decide a gate tap into a zone.</summary>
        void SendTap(string attendeeId, string zoneId, string gate);

        /// <summary>Tell the server someone tapped out of the venue.</summary>
        void SendExit(string attendeeId, string gate);
    }
}
