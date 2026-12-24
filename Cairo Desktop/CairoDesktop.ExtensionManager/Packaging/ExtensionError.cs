using System;

namespace CairoDesktop.ExtensionManager.Packaging
{
    public enum ExtensionError
    {
        InvalidSource,
        RepositoryNotFound,
        NoRelease,
        NoCompatibleBuild,
        NoExtensionInPackage,
        IncludedWithCairo,
        FileConflict,
        RateLimited,
        NetworkFailure,
        CorruptDownload
    }

    /// <summary>
    /// An expected failure that can be explained to the user. <see cref="Exception.Message"/> is for the log only;
    /// the window shows a localized message chosen by <see cref="Error"/>.
    /// </summary>
    public class ExtensionException : Exception
    {
        public ExtensionError Error { get; }

        /// <summary>
        /// The file, repository, or extension the error is about, if any
        /// </summary>
        public string Subject { get; }

        public ExtensionException(ExtensionError error, string subject = null, Exception innerException = null)
            : base($"{error}: {subject ?? innerException?.Message}", innerException)
        {
            Error = error;
            Subject = subject;
        }
    }
}
