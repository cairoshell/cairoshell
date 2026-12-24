using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace CairoDesktop.ExtensionManager.Packaging
{
    /// <summary>
    /// The .NET runtime that Cairo is running on, used to choose between the builds of an extension
    /// </summary>
    public class RuntimeTarget
    {
        private static readonly Regex FrameworkPattern = new Regex(@"^net4\d{1,2}$", RegexOptions.IgnoreCase);
        private static readonly Regex CorePattern = new Regex(@"^net(?<major>\d+)\.\d+(-windows[\d.]*)?$", RegexOptions.IgnoreCase);

        private readonly bool _isFramework;
        private readonly int _major;

        public static RuntimeTarget Current { get; } = new RuntimeTarget(
            RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.OrdinalIgnoreCase),
            Environment.Version.Major);

        public RuntimeTarget(bool isFramework, int major)
        {
            _isFramework = isFramework;
            _major = major;
        }

        /// <summary>
        /// Ranks a build by its target framework. Lower is better, and null means that the build cannot be loaded.
        /// </summary>
        /// <param name="targetFramework">Target framework moniker, or null if the build does not specify one</param>
        public int? Rank(string targetFramework)
        {
            if (string.IsNullOrEmpty(targetFramework))
            {
                // Might be compatible, but anything which says that it is should be preferred
                return int.MaxValue;
            }

            if (FrameworkPattern.IsMatch(targetFramework))
            {
                // Prefer the newest build that .NET Framework 4.8 can load. net48 and net480 are equivalent.
                int version = int.Parse(targetFramework.Substring(3).PadRight(3, '0'));
                return _isFramework && version <= 480 ? 480 - version : (int?)null;
            }

            Match match = CorePattern.Match(targetFramework);
            if (_isFramework || !match.Success || !int.TryParse(match.Groups["major"].Value, out int major) || major > _major)
            {
                return null;
            }

            return _major - major;
        }

        public override string ToString() => _isFramework ? ".NET Framework 4.8" : $".NET {_major}";
    }
}
