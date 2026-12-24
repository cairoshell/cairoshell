namespace CairoDesktop.ExtensionManager.Packaging
{
    public enum ExtensionState
    {
        Loaded,

        /// <summary>
        /// Present when Cairo started, but could not be loaded. For example, it may be built for a different version of .NET.
        /// </summary>
        NotLoaded,

        /// <summary>
        /// Not used, because Cairo includes its own copy
        /// </summary>
        Superseded,

        /// <summary>
        /// Installed or updated since Cairo started
        /// </summary>
        PendingInstall,

        /// <summary>
        /// Removed since Cairo started
        /// </summary>
        PendingRemoval
    }

    public enum ExtensionOrigin
    {
        GitHub,
        File,

        /// <summary>
        /// Copied to the user's Extensions folder without using the Extension Manager
        /// </summary>
        Manual,

        /// <summary>
        /// Installed for all users in Cairo's own folder
        /// </summary>
        Shared
    }

    /// <summary>
    /// An extension and its current state, for display
    /// </summary>
    public class ExtensionInfo
    {
        public string Name { get; set; }

        public string Version { get; set; }

        public RepositoryReference Repository { get; set; }

        public ExtensionOrigin Origin { get; set; }

        public ExtensionState State { get; set; }

        public bool CanRemove => Origin != ExtensionOrigin.Shared && State != ExtensionState.PendingRemoval;
    }
}
