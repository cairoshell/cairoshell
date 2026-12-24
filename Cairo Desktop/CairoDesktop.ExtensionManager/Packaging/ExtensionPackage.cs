using System;
using System.IO;
using System.Text.RegularExpressions;

namespace CairoDesktop.ExtensionManager.Packaging
{
    /// <summary>
    /// One build of an extension that can be installed: a GitHub release asset or a local file
    /// </summary>
    public class ExtensionPackage
    {
        // Name.zip, Name.dll, or either with a target framework: Name-net6.0-windows.zip
        private static readonly Regex FileNamePattern = new Regex(
            @"^(?<name>.+?)(-(?<framework>net\d[\d.]*(-windows[\d.]*)?))?\.(zip|dll)$", RegexOptions.IgnoreCase);

        /// <summary>
        /// Name of the extension, which is also the name of its main assembly
        /// </summary>
        public string Name { get; private set; }

        public string TargetFramework { get; private set; }

        /// <summary>
        /// Release tag, or null for a local file
        /// </summary>
        public string Version { get; private set; }

        /// <summary>
        /// Repository that the package was released in, or null for a local file
        /// </summary>
        public RepositoryReference Repository { get; private set; }

        public ReleaseAsset Asset { get; private set; }

        /// <summary>
        /// Path to a local file, or null for a release asset
        /// </summary>
        public string FilePath { get; private set; }

        private ExtensionPackage() { }

        /// <returns>The package, or null if the file is not a .zip or .dll</returns>
        public static ExtensionPackage FromFile(string path)
        {
            ExtensionPackage package = FromFileName(Path.GetFileName(path));

            if (package != null)
            {
                package.FilePath = path;
            }

            return package;
        }

        /// <returns>
        /// The package, or null if the asset is not a .dll or a .zip that is named for a target framework.
        /// Other .zip files in a release are unlikely to be extensions.
        /// </returns>
        public static ExtensionPackage FromAsset(ReleaseAsset asset, string version, RepositoryReference repository)
        {
            ExtensionPackage package = FromFileName(asset.Name);

            if (package == null || (package.TargetFramework == null && asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            package.Asset = asset;
            package.Version = version;
            package.Repository = repository;
            return package;
        }

        private static ExtensionPackage FromFileName(string fileName)
        {
            Match match = FileNamePattern.Match(fileName ?? "");

            if (!match.Success)
            {
                return null;
            }

            return new ExtensionPackage
            {
                Name = match.Groups["name"].Value,
                TargetFramework = match.Groups["framework"].Success ? match.Groups["framework"].Value : null
            };
        }

        public override string ToString() => Name;
    }
}
