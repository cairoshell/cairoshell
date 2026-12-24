using CairoDesktop.ExtensionManager.Packaging;
using Xunit;

namespace CairoDesktop.ExtensionManager.Tests
{
    public class RepositoryReferenceTests
    {
        [Theory]
        [InlineData("owner/repo")]
        [InlineData("  owner/repo ")]
        [InlineData("github.com/owner/repo")]
        [InlineData("https://github.com/owner/repo")]
        [InlineData("https://www.github.com/owner/repo/")]
        [InlineData("https://github.com/owner/repo.git")]
        [InlineData("https://github.com/owner/repo/releases/tag/v1.0")]
        [InlineData("https://github.com/owner/repo?tab=readme-ov-file")]
        [InlineData("https://github.com/owner/repo#install")]
        public void ParsesRepository(string input)
        {
            Assert.True(RepositoryReference.TryParse(input, out RepositoryReference repository));
            Assert.Equal("owner/repo", repository.ToString());
        }

        [Fact]
        public void KeepsDotsInName()
        {
            Assert.True(RepositoryReference.TryParse("owner/my.repo-1", out RepositoryReference repository));
            Assert.Equal("my.repo-1", repository.Name);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("owner")]
        [InlineData("owner/repo/extra")]
        [InlineData("owner/..")]
        [InlineData("https://example.com/owner/repo")]
        [InlineData("https://github.com.example.com/owner/repo")]
        [InlineData(@"C:\Extensions\Extension.zip")]
        public void RejectsAnythingElse(string input)
        {
            Assert.False(RepositoryReference.TryParse(input, out _));
        }
    }
}
