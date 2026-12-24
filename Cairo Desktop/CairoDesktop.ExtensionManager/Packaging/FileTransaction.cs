using System;
using System.Collections.Generic;
using System.IO;

namespace CairoDesktop.ExtensionManager.Packaging
{
    /// <summary>
    /// Replaces and removes files in a folder, undoing everything unless <see cref="Commit"/> is called.
    /// Assemblies that are loaded can't be overwritten or deleted, but can be renamed. Files are therefore renamed out
    /// of the way, and any that are still in use after committing are left for <see cref="DeleteRetiredFiles"/>.
    /// </summary>
    internal sealed class FileTransaction : IDisposable
    {
        // Extensions are only loaded from files ending in .dll
        private const string RetiredSuffix = ".replaced-";

        private readonly List<string> _added = new List<string>();
        private readonly List<(string original, string retired)> _retired = new List<(string, string)>();
        private bool _committed;

        public void Replace(string source, string destination)
        {
            Remove(destination);
            _added.Add(destination);
            File.Copy(source, destination);
        }

        public void Remove(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string retired = path + RetiredSuffix + Guid.NewGuid().ToString("N");
            File.Move(path, retired);
            _retired.Add((path, retired));
        }

        public void Commit()
        {
            _committed = true;

            foreach (var (_, retired) in _retired)
            {
                TryDelete(retired);
            }
        }

        public void Dispose()
        {
            if (_committed)
            {
                return;
            }

            foreach (string path in _added)
            {
                TryDelete(path);
            }

            foreach (var (original, retired) in _retired)
            {
                File.Move(retired, original);
            }
        }

        /// <summary>
        /// Deletes files that were still in use when they were replaced or removed
        /// </summary>
        public static void DeleteRetiredFiles(string folder)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (string path in Directory.GetFiles(folder, "*" + RetiredSuffix + "*"))
            {
                TryDelete(path);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
