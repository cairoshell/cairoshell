using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CairoDesktop.ExtensionManager.Packaging
{
    public class Release
    {
        public string Tag { get; set; }

        public List<ReleaseAsset> Assets { get; } = new List<ReleaseAsset>();
    }

    public class ReleaseAsset
    {
        public string Name { get; set; }

        public string DownloadUrl { get; set; }

        /// <summary>
        /// SHA-256 hash in hexadecimal, or null if it is not known
        /// </summary>
        public string Sha256 { get; set; }
    }

    public interface IReleaseSource
    {
        /// <summary>
        /// Gets the latest release, not including pre-releases
        /// </summary>
        Task<Release> GetLatestReleaseAsync(RepositoryReference repository, CancellationToken cancellationToken);

        /// <summary>
        /// Downloads and verifies a release asset
        /// </summary>
        Task DownloadAsync(ReleaseAsset asset, string destinationPath, CancellationToken cancellationToken);
    }
}
