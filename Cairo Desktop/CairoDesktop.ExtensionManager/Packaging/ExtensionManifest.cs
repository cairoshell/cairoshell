using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CairoDesktop.ExtensionManager.Packaging
{
    /// <summary>
    /// The list of extensions installed by the Extension Manager, stored as JSON
    /// </summary>
    public class ExtensionManifest
    {
        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions { WriteIndented = true };

        public List<InstalledExtension> Extensions { get; set; } = new List<InstalledExtension>();

        /// <summary>
        /// Loads the manifest. If it is missing or damaged, the result is empty. The files of extensions it listed are
        /// then treated like any others that the user added to the Extensions folder, so they can still be removed.
        /// </summary>
        public static ExtensionManifest Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    ExtensionManifest manifest = JsonSerializer.Deserialize<ExtensionManifest>(File.ReadAllText(path));

                    if (manifest?.Extensions != null)
                    {
                        manifest.Extensions.RemoveAll(e => string.IsNullOrEmpty(e?.Name) || e.Files == null);
                        return manifest;
                    }
                }
            }
            catch (JsonException) { }

            return new ExtensionManifest();
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            // Write to a temporary file first so that a failure can't leave a partial manifest
            string temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this, SerializerOptions));

            if (File.Exists(path))
            {
                File.Replace(temporaryPath, path, null);
            }
            else
            {
                File.Move(temporaryPath, path);
            }
        }

        public InstalledExtension Find(string name)
        {
            return Extensions.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public InstalledExtension FindOwner(string fileName)
        {
            return Extensions.FirstOrDefault(e => e.Files.Contains(fileName, StringComparer.OrdinalIgnoreCase));
        }
    }
}
