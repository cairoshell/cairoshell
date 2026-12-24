using CairoDesktop.Common.Localization;
using CairoDesktop.ExtensionManager.Packaging;

namespace CairoDesktop.ExtensionManager
{
    /// <summary>
    /// A row in the list of extensions
    /// </summary>
    public class ExtensionViewModel
    {
        public ExtensionInfo Info { get; }

        /// <summary>
        /// The available update, or null if there isn't one
        /// </summary>
        public ExtensionPackage Update { get; }

        public string Name => Info.Name;

        public bool HasUpdate => Update != null;

        public bool CanRemove => Info.CanRemove;

        public string UpdateLabel => string.Format(DisplayString.sExtensionManager_Update, Update?.Version);

        public string UpdateAccessibleName => $"{UpdateLabel}: {Name}";

        public string RemoveAccessibleName => $"{DisplayString.sExtensionManager_Remove}: {Name}";

        public ExtensionViewModel(ExtensionInfo info, ExtensionPackage update)
        {
            Info = info;
            Update = update;
        }

        public string Source
        {
            get
            {
                switch (Info.Origin)
                {
                    case ExtensionOrigin.GitHub:
                        return $"{Info.Repository} \u00b7 {Info.Version}";

                    case ExtensionOrigin.File:
                        return DisplayString.sExtensionManager_SourceFile;

                    case ExtensionOrigin.Shared:
                        return DisplayString.sExtensionManager_SourceShared;

                    default:
                        return DisplayString.sExtensionManager_SourceManual;
                }
            }
        }

        public string Status
        {
            get
            {
                switch (Info.State)
                {
                    case ExtensionState.NotLoaded:
                        return DisplayString.sExtensionManager_NotLoaded;

                    case ExtensionState.Superseded:
                        return DisplayString.sExtensionManager_Superseded;

                    case ExtensionState.PendingInstall:
                        return DisplayString.sExtensionManager_PendingInstall;

                    case ExtensionState.PendingRemoval:
                        return DisplayString.sExtensionManager_PendingRemoval;

                    default:
                        return null;
                }
            }
        }

        public string StatusTooltip
        {
            get
            {
                switch (Info.State)
                {
                    case ExtensionState.NotLoaded:
                        return DisplayString.sExtensionManager_NotLoadedTooltip;

                    case ExtensionState.Superseded:
                        return DisplayString.sExtensionManager_SupersededTooltip;

                    default:
                        return null;
                }
            }
        }

        // Used by accessibility tools to identify the row
        public override string ToString() => Name;
    }
}
