using CairoDesktop.ExtensionManager.Packaging;
using System.Linq;
using Xunit;

namespace CairoDesktop.ExtensionManager.Tests
{
    public class RuntimeTargetTests
    {
        [Theory]
        [InlineData(true, 4, "net480")]
        [InlineData(false, 6, "net6.0-windows")]
        [InlineData(false, 8, "net6.0-windows")]
        [InlineData(false, 10, "net10.0-windows")]
        public void ChoosesNewestCompatibleBuild(bool isFramework, int major, string expected)
        {
            var runtime = new RuntimeTarget(isFramework, major);
            string[] builds = { null, "net472", "net480", "net6.0-windows", "net10.0-windows" };

            Assert.Equal(expected, builds.Where(b => runtime.Rank(b) != null).OrderBy(b => runtime.Rank(b)).First());
        }

        [Theory]
        [InlineData(true, 4, "net6.0-windows")]
        [InlineData(true, 4, "net481")]
        [InlineData(false, 6, "net480")]
        [InlineData(false, 6, "net10.0-windows")]
        [InlineData(false, 6, "netstandard2.0")]
        public void RejectsIncompatibleBuild(bool isFramework, int major, string build)
        {
            Assert.Null(new RuntimeTarget(isFramework, major).Rank(build));
        }

        [Theory]
        [InlineData("net48")]
        [InlineData("net480")]
        public void AcceptsEitherNameForFramework48(string build)
        {
            Assert.Equal(0, new RuntimeTarget(true, 4).Rank(build));
        }

        [Fact]
        public void AcceptsWindowsVersion()
        {
            Assert.Equal(0, new RuntimeTarget(false, 6).Rank("net6.0-windows10.0.19041.0"));
        }
    }
}
