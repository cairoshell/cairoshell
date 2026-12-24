using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace CairoDesktop.ExtensionManager.Packaging
{
    /// <summary>
    /// Finds, installs, updates, and removes extensions in the user's Extensions folder.
    /// Extensions are only loaded when Cairo starts, so all changes take effect after a restart.
    /// </summary>
    public class ExtensionInstaller
    {
        private static readonly string[] DocumentationFileTypes = { "", ".md", ".txt" };

        private readonly ExtensionPaths _paths;
        private readonly IReleaseSource _releaseSource;
        private readonly RuntimeTarget _runtime;
        private readonly Func<IEnumerable<string>> _getLoadedFiles;

        // Guards the manifest, the Extensions folder, and the fields below
        private readonly object _lock = new object();
        private readonly HashSet<string> _pendingInstalls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ExtensionInfo> _pendingRemovals = new Dictionary<string, ExtensionInfo>(StringComparer.OrdinalIgnoreCase);

        public string ExtensionsFolder => _paths.ExtensionsFolder;

        public bool IsRestartPending
        {
            get
            {
                lock (_lock)
                {
                    return _pendingInstalls.Count > 0 || _pendingRemovals.Count > 0;
                }
            }
        }

        public ExtensionInstaller(IReleaseSource releaseSource) : this(new ExtensionPaths(), releaseSource, RuntimeTarget.Current, GetLoadedAssemblyFiles) { }

        /// <param name="getLoadedFiles">Gets the paths of all assemblies that are currently loaded</param>
        public ExtensionInstaller(ExtensionPaths paths, IReleaseSource releaseSource, RuntimeTarget runtime, Func<IEnumerable<string>> getLoadedFiles)
        {
            _paths = paths;
            _releaseSource = releaseSource;
            _runtime = runtime;
            _getLoadedFiles = getLoadedFiles;

            FileTransaction.DeleteRetiredFiles(_paths.ExtensionsFolder);
        }

        /// <summary>
        /// Lists the extensions which are installed, or were removed since Cairo started
        /// </summary>
        public IReadOnlyList<ExtensionInfo> GetExtensions()
        {
            var loadedFiles = new HashSet<string>(_getLoadedFiles(), StringComparer.OrdinalIgnoreCase);
            var extensions = new List<ExtensionInfo>();

            lock (_lock)
            {
                ExtensionManifest manifest = ExtensionManifest.Load(_paths.ManifestFile);

                foreach (InstalledExtension extension in manifest.Extensions)
                {
                    RepositoryReference repository = extension.GetRepository();

                    extensions.Add(new ExtensionInfo
                    {
                        Name = extension.Name,
                        Version = repository != null ? extension.Version : null,
                        Repository = repository,
                        Origin = repository != null ? ExtensionOrigin.GitHub : ExtensionOrigin.File,
                        State = GetState(extension.Name, extension.Files.Select(f => Path.Combine(_paths.ExtensionsFolder, f)), loadedFiles)
                    });
                }

                foreach (string path in GetAssemblies(_paths.ExtensionsFolder).Where(p => manifest.FindOwner(Path.GetFileName(p)) == null))
                {
                    string name = Path.GetFileNameWithoutExtension(path);

                    extensions.Add(new ExtensionInfo
                    {
                        Name = name,
                        Origin = ExtensionOrigin.Manual,
                        State = GetState(name, new[] { path }, loadedFiles)
                    });
                }

                extensions.AddRange(_pendingRemovals.Values);
            }

            foreach (string path in GetAssemblies(_paths.SharedExtensionsFolder))
            {
                extensions.Add(new ExtensionInfo
                {
                    Name = Path.GetFileNameWithoutExtension(path),
                    Origin = ExtensionOrigin.Shared,
                    State = loadedFiles.Contains(path) ? ExtensionState.Loaded : ExtensionState.NotLoaded
                });
            }

            return extensions.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>
        /// Finds the extensions offered by a source, choosing the best build of each for this version of Cairo
        /// </summary>
        /// <param name="source">GitHub repository, or path to a .zip or .dll file</param>
        /// <exception cref="ExtensionException">Nothing can be installed from the source</exception>
        public async Task<IReadOnlyList<ExtensionPackage>> FindPackagesAsync(string source, CancellationToken cancellationToken = default)
        {
            source = source?.Trim().Trim('"') ?? "";

            if (File.Exists(source) && Path.IsPathRooted(source))
            {
                ExtensionPackage package = ExtensionPackage.FromFile(source) ?? throw new ExtensionException(ExtensionError.NoExtensionInPackage, Path.GetFileName(source));
                return SelectPackages(new[] { package }, Path.GetFileName(source));
            }

            if (!RepositoryReference.TryParse(source, out RepositoryReference repository))
            {
                throw new ExtensionException(ExtensionError.InvalidSource, source);
            }

            return await FindPackagesAsync(repository, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Installs an extension, replacing any existing version of it
        /// </summary>
        /// <exception cref="ExtensionException">The package can't be installed. No changes were made.</exception>
        public async Task InstallAsync(ExtensionPackage package, CancellationToken cancellationToken = default)
        {
            string workingFolder = Path.Combine(Path.GetTempPath(), "CairoExtension-" + Guid.NewGuid().ToString("N"));
            string contentFolder = Path.Combine(workingFolder, "Content");

            try
            {
                Directory.CreateDirectory(contentFolder);

                string packagePath = package.FilePath;
                if (packagePath == null)
                {
                    packagePath = Path.Combine(workingFolder, "Package" + Path.GetExtension(package.Asset.Name));
                    await _releaseSource.DownloadAsync(package.Asset, packagePath, cancellationToken).ConfigureAwait(false);
                }

                await Task.Run(() =>
                {
                    Unpack(package, packagePath, contentFolder);
                    InstallFiles(package, contentFolder);
                }).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    Directory.Delete(workingFolder, true);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }

        public void Remove(ExtensionInfo extension)
        {
            if (!extension.CanRemove)
            {
                throw new InvalidOperationException($"{extension.Name} can't be removed.");
            }

            lock (_lock)
            {
                ExtensionManifest manifest = ExtensionManifest.Load(_paths.ManifestFile);
                InstalledExtension installed = manifest.Find(extension.Name);

                using (var transaction = new FileTransaction())
                {
                    foreach (string file in installed?.Files ?? new List<string> { extension.Name + ".dll" })
                    {
                        transaction.Remove(Path.Combine(_paths.ExtensionsFolder, file));
                    }

                    if (installed != null)
                    {
                        manifest.Extensions.Remove(installed);
                        manifest.Save(_paths.ManifestFile);
                    }

                    transaction.Commit();
                }

                _pendingInstalls.Remove(extension.Name);
                _pendingRemovals[extension.Name] = new ExtensionInfo
                {
                    Name = extension.Name,
                    Version = extension.Version,
                    Repository = extension.Repository,
                    Origin = extension.Origin,
                    State = ExtensionState.PendingRemoval
                };
            }
        }

        /// <summary>
        /// Gets the latest package of each extension from GitHub that has a different release than the one installed
        /// </summary>
        /// <exception cref="ExtensionException">
        /// Updates could not be checked. Repositories that no longer offer a suitable release are skipped instead.
        /// </exception>
        public async Task<IReadOnlyList<ExtensionPackage>> FindUpdatesAsync(CancellationToken cancellationToken = default)
        {
            List<InstalledExtension> installed;

            lock (_lock)
            {
                installed = ExtensionManifest.Load(_paths.ManifestFile).Extensions;
            }

            var updates = new List<ExtensionPackage>();

            foreach (var group in installed.Where(e => e.GetRepository() != null).GroupBy(e => e.GetRepository().ToString(), StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    IReadOnlyList<ExtensionPackage> packages = await FindPackagesAsync(group.First().GetRepository(), cancellationToken).ConfigureAwait(false);

                    updates.AddRange(packages.Where(p => group.Any(e =>
                        string.Equals(e.Name, p.Name, StringComparison.OrdinalIgnoreCase) && e.Version != p.Version)));
                }
                catch (ExtensionException e) when (e.Error != ExtensionError.NetworkFailure && e.Error != ExtensionError.RateLimited) { }
            }

            return updates;
        }

        private async Task<IReadOnlyList<ExtensionPackage>> FindPackagesAsync(RepositoryReference repository, CancellationToken cancellationToken)
        {
            Release release = await _releaseSource.GetLatestReleaseAsync(repository, cancellationToken).ConfigureAwait(false);

            return SelectPackages(
                release.Assets.Select(a => ExtensionPackage.FromAsset(a, release.Tag, repository)).Where(p => p != null).ToList(),
                repository.ToString());
        }

        private IReadOnlyList<ExtensionPackage> SelectPackages(IReadOnlyCollection<ExtensionPackage> packages, string source)
        {
            if (packages.Count == 0)
            {
                throw new ExtensionException(ExtensionError.NoExtensionInPackage, source);
            }

            List<ExtensionPackage> compatible = packages
                .Where(p => _runtime.Rank(p.TargetFramework) != null)
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderBy(p => _runtime.Rank(p.TargetFramework)).First())
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (compatible.Count == 0)
            {
                throw new ExtensionException(ExtensionError.NoCompatibleBuild, source);
            }

            List<ExtensionPackage> available = compatible.Where(p => !IsIncludedWithCairo(p.Name + ".dll")).ToList();

            if (available.Count == 0)
            {
                throw new ExtensionException(ExtensionError.IncludedWithCairo, compatible[0].Name);
            }

            return available;
        }

        private static void Unpack(ExtensionPackage package, string packagePath, string destinationFolder)
        {
            if (!packagePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(packagePath, Path.Combine(destinationFolder, package.Name + ".dll"));
                return;
            }

            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(packagePath))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        // Extensions are only loaded from the top of the Extensions folder, so folders are not preserved.
                        // This also means that entries can't be written outside of the destination.
                        string fileName = entry.FullName.Replace('\\', '/').Split('/').Last();

                        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || fileName.Trim('.', ' ').Length == 0)
                        {
                            continue;
                        }

                        string destination = Path.Combine(destinationFolder, fileName);

                        if (DocumentationFileTypes.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (File.Exists(destination))
                        {
                            throw new ExtensionException(ExtensionError.FileConflict, fileName);
                        }

                        entry.ExtractToFile(destination);
                    }
                }
            }
            catch (InvalidDataException e)
            {
                throw new ExtensionException(ExtensionError.CorruptDownload, Path.GetFileName(package.FilePath ?? package.Asset.Name), e);
            }
        }

        private void InstallFiles(ExtensionPackage package, string sourceFolder)
        {
            List<string> allFiles = Directory.GetFiles(sourceFolder).Select(Path.GetFileName).ToList();

            if (!allFiles.Any(f => IsAssembly(f) && IsManagedAssembly(Path.Combine(sourceFolder, f))))
            {
                throw new ExtensionException(ExtensionError.NoExtensionInPackage, package.Name);
            }

            // Cairo's own copies of its assemblies are always used, so leave out any that were packaged by mistake
            List<string> files = allFiles.Where(f => !IsIncludedWithCairo(f)).ToList();

            if (!files.Any(IsAssembly))
            {
                throw new ExtensionException(ExtensionError.IncludedWithCairo, package.Name);
            }

            lock (_lock)
            {
                ExtensionManifest manifest = ExtensionManifest.Load(_paths.ManifestFile);
                InstalledExtension previous = manifest.Find(package.Name);

                string conflict = files.FirstOrDefault(f => manifest.FindOwner(f) is InstalledExtension owner && owner != previous);
                if (conflict != null)
                {
                    throw new ExtensionException(ExtensionError.FileConflict, conflict);
                }

                Directory.CreateDirectory(_paths.ExtensionsFolder);

                using (var transaction = new FileTransaction())
                {
                    foreach (string file in files)
                    {
                        transaction.Replace(Path.Combine(sourceFolder, file), Path.Combine(_paths.ExtensionsFolder, file));
                    }

                    if (previous != null)
                    {
                        foreach (string file in previous.Files.Except(files, StringComparer.OrdinalIgnoreCase))
                        {
                            transaction.Remove(Path.Combine(_paths.ExtensionsFolder, file));
                        }

                        manifest.Extensions.Remove(previous);
                    }

                    manifest.Extensions.Add(new InstalledExtension
                    {
                        Name = package.Name,
                        Version = package.Version,
                        Owner = package.Repository?.Owner,
                        Repo = package.Repository?.Name,
                        Files = files
                    });
                    manifest.Save(_paths.ManifestFile);

                    transaction.Commit();
                }

                _pendingRemovals.Remove(package.Name);
                _pendingInstalls.Add(package.Name);
            }
        }

        private ExtensionState GetState(string name, IEnumerable<string> files, HashSet<string> loadedFiles)
        {
            if (_pendingInstalls.Contains(name))
            {
                return ExtensionState.PendingInstall;
            }

            if (files.Any(loadedFiles.Contains))
            {
                return ExtensionState.Loaded;
            }

            return IsIncludedWithCairo(name + ".dll") ? ExtensionState.Superseded : ExtensionState.NotLoaded;
        }

        private bool IsIncludedWithCairo(string fileName)
        {
            return File.Exists(Path.Combine(_paths.ApplicationFolder, fileName)) || File.Exists(Path.Combine(_paths.SharedExtensionsFolder, fileName));
        }

        private static bool IsAssembly(string fileName) => fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

        private static bool IsManagedAssembly(string path)
        {
            try
            {
                AssemblyName.GetAssemblyName(path);
                return true;
            }
            catch (BadImageFormatException)
            {
                return false;
            }
        }

        private static IEnumerable<string> GetAssemblies(string folder)
        {
            // The search pattern alone can match longer file types on .NET Framework
            return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dll").Where(IsAssembly) : Enumerable.Empty<string>();
        }

        private static IEnumerable<string> GetLoadedAssemblyFiles()
        {
            return AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic).Select(a => a.Location);
        }
    }
}
