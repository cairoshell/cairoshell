using CairoDesktop.ExtensionManager.Packaging;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CairoDesktop.ExtensionManager.Tests
{
    public sealed class ExtensionInstallerTests : IDisposable
    {
        private static readonly byte[] AssemblyTemplate = File.ReadAllBytes(typeof(ExtensionInstallerTests).Assembly.Location);

        private readonly string _root = Path.Combine(Path.GetTempPath(), "CairoTests-" + Guid.NewGuid().ToString("N"));
        private readonly ExtensionPaths _paths;
        private readonly FakeReleaseSource _source = new FakeReleaseSource();
        private readonly List<string> _loadedFiles = new List<string>();
        private readonly ExtensionInstaller _installer;

        public ExtensionInstallerTests()
        {
            _paths = new ExtensionPaths(Path.Combine(_root, "Cairo"), Path.Combine(_root, "Data"));
            Directory.CreateDirectory(_paths.SharedExtensionsFolder);
            Directory.CreateDirectory(_paths.ExtensionsFolder);
            _installer = CreateInstaller();
        }

        public void Dispose() => Directory.Delete(_root, true);

        [Fact]
        public async Task InstallsFromGitHub()
        {
            _source.AddRelease("owner/repo", "v1", ("Example-net6.0-windows.zip", Zip(("Example.dll", "6"), ("Helper.dll", "h"), ("README.md", "r"))),
                ("Example-net480.zip", Zip(("Example.dll", "480"))), ("Source.tar.gz", new byte[0]));

            ExtensionPackage package = Assert.Single(await _installer.FindPackagesAsync("owner/repo"));
            await _installer.InstallAsync(package);

            Assert.Equal(new[] { "Example.dll", "Helper.dll" }, InstalledFiles());
            Assert.Equal("6", Read("Example.dll"));
            Assert.True(_installer.IsRestartPending);

            ExtensionInfo extension = Assert.Single(_installer.GetExtensions());
            Assert.Equal("Example", extension.Name);
            Assert.Equal("v1", extension.Version);
            Assert.Equal("owner/repo", extension.Repository.ToString());
            Assert.Equal(ExtensionOrigin.GitHub, extension.Origin);
            Assert.Equal(ExtensionState.PendingInstall, extension.State);
        }

        [Fact]
        public async Task InstallsFromFile()
        {
            string path = Path.Combine(_root, "Example-net6.0-windows.dll");
            File.WriteAllBytes(path, Assembly("content"));

            await _installer.InstallAsync(Assert.Single(await _installer.FindPackagesAsync($"\"{path}\"")));

            Assert.Equal("content", Read("Example.dll"));
            Assert.Equal(ExtensionOrigin.File, Assert.Single(_installer.GetExtensions()).Origin);
            Assert.Empty(await _installer.FindUpdatesAsync());
        }

        [Fact]
        public async Task OffersEachExtensionInRelease()
        {
            _source.AddRelease("owner/repo", "v1", ("B-net6.0-windows.zip", Zip(("B.dll", ""))), ("A.dll", new byte[0]), ("A-net6.0-windows.dll", new byte[0]));

            IReadOnlyList<ExtensionPackage> packages = await _installer.FindPackagesAsync("owner/repo");

            Assert.Equal(new[] { "A", "B" }, packages.Select(p => p.Name));
            Assert.Equal("net6.0-windows", packages[0].TargetFramework);
        }

        [Fact]
        public async Task UpdatesAndRemovesObsoleteFiles()
        {
            await Install("v1", ("Example.dll", "1"), ("Old.dll", "1"));
            Assert.Empty(await _installer.FindUpdatesAsync());

            _source.AddRelease("owner/repo", "v2", ("Example-net6.0-windows.zip", Zip(("Example.dll", "2"), ("New.dll", "2"))));
            ExtensionPackage update = Assert.Single(await _installer.FindUpdatesAsync());
            await _installer.InstallAsync(update);

            Assert.Equal("v2", update.Version);
            Assert.Equal(new[] { "Example.dll", "New.dll" }, InstalledFiles());
            Assert.Equal("2", Read("Example.dll"));
            Assert.Equal("v2", Assert.Single(_installer.GetExtensions()).Version);
        }

        [Fact]
        public async Task SkipsUnavailableRepositoriesWhenCheckingForUpdates()
        {
            await Install("v1", ("Example.dll", ""));
            _source.Error = new ExtensionException(ExtensionError.RepositoryNotFound);

            Assert.Empty(await _installer.FindUpdatesAsync());
        }

        [Fact]
        public async Task ReportsNetworkFailureWhenCheckingForUpdates()
        {
            await Install("v1", ("Example.dll", ""));
            _source.Error = new ExtensionException(ExtensionError.NetworkFailure);

            await AssertError(ExtensionError.NetworkFailure, () => _installer.FindUpdatesAsync());
        }

        [Fact]
        public async Task RemovesInstalledExtension()
        {
            await Install("v1", ("Example.dll", ""), ("Helper.dll", ""));

            _installer.Remove(Assert.Single(_installer.GetExtensions()));

            Assert.Empty(InstalledFiles());
            ExtensionInfo removed = Assert.Single(_installer.GetExtensions());
            Assert.Equal(ExtensionState.PendingRemoval, removed.State);
            Assert.False(removed.CanRemove);
            Assert.Empty(CreateInstaller().GetExtensions());
        }

        [Fact]
        public void ListsAndRemovesManuallyAddedExtension()
        {
            File.WriteAllText(Path.Combine(_paths.ExtensionsFolder, "Manual.dll"), "");

            ExtensionInfo extension = Assert.Single(_installer.GetExtensions());
            Assert.Equal(ExtensionOrigin.Manual, extension.Origin);

            _installer.Remove(extension);
            Assert.Empty(InstalledFiles());
        }

        [Fact]
        public async Task CanReinstallAfterRemoving()
        {
            await Install("v1", ("Example.dll", ""));
            _installer.Remove(Assert.Single(_installer.GetExtensions()));
            await Install("v1", ("Example.dll", ""));

            Assert.Equal(ExtensionState.PendingInstall, Assert.Single(_installer.GetExtensions()).State);
        }

        [Fact]
        public void ReportsWhetherExtensionIsLoaded()
        {
            string loaded = Path.Combine(_paths.ExtensionsFolder, "A.dll");
            File.WriteAllText(loaded, "");
            File.WriteAllText(Path.Combine(_paths.ExtensionsFolder, "B.dll"), "");
            _loadedFiles.Add(loaded);

            Assert.Equal(new[] { ExtensionState.Loaded, ExtensionState.NotLoaded }, _installer.GetExtensions().Select(e => e.State));
        }

        [Fact]
        public void SharedExtensionCannotBeRemoved()
        {
            File.WriteAllText(Path.Combine(_paths.SharedExtensionsFolder, "Shared.dll"), "");

            ExtensionInfo extension = Assert.Single(_installer.GetExtensions());
            Assert.Equal(ExtensionOrigin.Shared, extension.Origin);
            Assert.Throws<InvalidOperationException>(() => _installer.Remove(extension));
        }

        [Fact]
        public async Task DoesNotInstallCopiesOfCairoAssemblies()
        {
            File.WriteAllText(Path.Combine(_paths.ApplicationFolder, "CairoDesktop.Common.dll"), "");

            await Install("v1", ("Example.dll", ""), ("CairoDesktop.Common.dll", ""));

            Assert.Equal(new[] { "Example.dll" }, InstalledFiles());
        }

        [Fact]
        public async Task RejectsExtensionIncludedWithCairo()
        {
            File.WriteAllText(Path.Combine(_paths.ApplicationFolder, "Example.dll"), "");
            _source.AddRelease("owner/repo", "v1", ("Example.dll", new byte[0]));

            await AssertError(ExtensionError.IncludedWithCairo, () => _installer.FindPackagesAsync("owner/repo"));
        }

        [Fact]
        public async Task RejectsFileOwnedByAnotherExtension()
        {
            await Install("v1", ("Example.dll", "1"), ("Helper.dll", "1"));
            _source.AddRelease("owner/other", "v1", ("Other-net6.0-windows.zip", Zip(("Other.dll", ""), ("Helper.dll", "2"))));
            ExtensionPackage other = Assert.Single(await _installer.FindPackagesAsync("owner/other"));

            await AssertError(ExtensionError.FileConflict, () => _installer.InstallAsync(other));

            Assert.Equal(new[] { "Example.dll", "Helper.dll" }, InstalledFiles());
            Assert.Equal("1", Read("Helper.dll"));
        }

        [Fact]
        public async Task RestoresFilesWhenInstallFails()
        {
            await Install("v1", ("Example.dll", "1"), ("Old.dll", "1"));
            _source.AddRelease("owner/repo", "v2", ("Example-net6.0-windows.zip", Zip(("Example.dll", "2"), ("New.dll", "2"))));
            ExtensionPackage update = Assert.Single(await _installer.FindUpdatesAsync());

            // Prevent the manifest from being written
            Directory.CreateDirectory(_paths.ManifestFile + ".tmp");
            await Assert.ThrowsAnyAsync<Exception>(() => _installer.InstallAsync(update));

            Assert.Equal(new[] { "Example.dll", "Old.dll" }, InstalledFiles());
            Assert.Equal("1", Read("Example.dll"));
            Assert.Equal("v1", Assert.Single(_installer.GetExtensions()).Version);
        }

        [Fact]
        public async Task KeepsZipEntriesInsideExtensionsFolder()
        {
            await Install("v1", ("../../Example.dll", ""), (@"..\..\Helper.dll", ""), ("folder/..", ""));

            Assert.Equal(new[] { "Example.dll", "Helper.dll" }, InstalledFiles());
            Assert.Empty(Directory.GetFiles(_root));
        }

        [Theory]
        [InlineData("Example-net10.0-windows.zip", ExtensionError.NoCompatibleBuild)]
        [InlineData("Example.exe", ExtensionError.NoExtensionInPackage)]
        [InlineData("Example_1.0_windows_amd64.zip", ExtensionError.NoExtensionInPackage)]
        public async Task ExplainsUnsuitableRelease(string asset, ExtensionError expected)
        {
            _source.AddRelease("owner/repo", "v1", (asset, new byte[0]));

            await AssertError(expected, () => _installer.FindPackagesAsync("owner/repo"));
        }

        [Fact]
        public async Task ExplainsInvalidSource()
        {
            await AssertError(ExtensionError.InvalidSource, () => _installer.FindPackagesAsync("nonsense"));
        }

        [Fact]
        public async Task ExplainsDamagedOrEmptyArchive()
        {
            _source.AddRelease("owner/repo", "v1", ("Damaged-net6.0-windows.zip", new byte[] { 1, 2, 3 }), ("Empty-net6.0-windows.zip", Zip(("README.md", ""))));
            IReadOnlyList<ExtensionPackage> packages = await _installer.FindPackagesAsync("owner/repo");

            await AssertError(ExtensionError.CorruptDownload, () => _installer.InstallAsync(packages[0]));
            await AssertError(ExtensionError.NoExtensionInPackage, () => _installer.InstallAsync(packages[1]));
            Assert.False(_installer.IsRestartPending);
        }

        [Fact]
        public async Task RejectsFileThatIsNotAnAssembly()
        {
            string path = Path.Combine(_root, "Example.dll");
            File.WriteAllText(path, "not an assembly");

            await AssertError(ExtensionError.NoExtensionInPackage, async () => await _installer.InstallAsync(Assert.Single(await _installer.FindPackagesAsync(path))));
            Assert.Empty(InstalledFiles());
        }

        [Fact]
        public void IdentifiesCopyOfExtensionIncludedWithCairo()
        {
            File.WriteAllText(Path.Combine(_paths.ApplicationFolder, "Example.dll"), "");
            File.WriteAllText(Path.Combine(_paths.ExtensionsFolder, "Example.dll"), "");

            Assert.Equal(ExtensionState.Superseded, Assert.Single(_installer.GetExtensions()).State);
        }

        [Fact]
        public async Task DamagedManifestDoesNotHideExtensions()
        {
            await Install("v1", ("Example.dll", ""));
            File.WriteAllText(_paths.ManifestFile, "{");

            Assert.Equal(ExtensionOrigin.Manual, Assert.Single(CreateInstaller().GetExtensions()).Origin);
        }

        [Fact]
        public void DeletesReplacedFilesOnStart()
        {
            File.WriteAllText(Path.Combine(_paths.ExtensionsFolder, "Example.dll.replaced-1"), "");

            CreateInstaller();

            Assert.Empty(InstalledFiles());
        }

        private ExtensionInstaller CreateInstaller() => new ExtensionInstaller(_paths, _source, new RuntimeTarget(false, 6), () => _loadedFiles);

        private async Task Install(string version, params (string, string)[] files)
        {
            _source.AddRelease("owner/repo", version, ("Example-net6.0-windows.zip", Zip(files)));
            await _installer.InstallAsync(Assert.Single(await _installer.FindPackagesAsync("owner/repo")));
        }

        private string[] InstalledFiles() => Directory.GetFiles(_paths.ExtensionsFolder).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).ToArray();

        private string Read(string file)
        {
            byte[] content = File.ReadAllBytes(Path.Combine(_paths.ExtensionsFolder, file));
            return Encoding.UTF8.GetString(content, AssemblyTemplate.Length, content.Length - AssemblyTemplate.Length);
        }

        /// <summary>
        /// Creates a valid assembly that can be told apart from others by the text at the end
        /// </summary>
        private static byte[] Assembly(string content) => AssemblyTemplate.Concat(Encoding.UTF8.GetBytes(content)).ToArray();

        private static async Task AssertError(ExtensionError expected, Func<Task> action)
        {
            Assert.Equal(expected, (await Assert.ThrowsAsync<ExtensionException>(action)).Error);
        }

        private static byte[] Zip(params (string name, string content)[] files)
        {
            using (var stream = new MemoryStream())
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    foreach (var (name, content) in files)
                    {
                        using (Stream entry = archive.CreateEntry(name).Open())
                        {
                            entry.Write(Assembly(content));
                        }
                    }
                }

                return stream.ToArray();
            }
        }

        private class FakeReleaseSource : IReleaseSource
        {
            private readonly Dictionary<string, Release> _releases = new Dictionary<string, Release>();
            private readonly Dictionary<ReleaseAsset, byte[]> _content = new Dictionary<ReleaseAsset, byte[]>();

            public ExtensionException Error { get; set; }

            public void AddRelease(string repository, string tag, params (string name, byte[] content)[] assets)
            {
                var release = new Release { Tag = tag };

                foreach (var (name, content) in assets)
                {
                    var asset = new ReleaseAsset { Name = name };
                    release.Assets.Add(asset);
                    _content[asset] = content;
                }

                _releases[repository] = release;
            }

            public Task<Release> GetLatestReleaseAsync(RepositoryReference repository, CancellationToken cancellationToken)
            {
                return Error != null ? Task.FromException<Release>(Error) : Task.FromResult(_releases[repository.ToString()]);
            }

            public Task DownloadAsync(ReleaseAsset asset, string destinationPath, CancellationToken cancellationToken)
            {
                File.WriteAllBytes(destinationPath, _content[asset]);
                return Task.CompletedTask;
            }
        }
    }
}
