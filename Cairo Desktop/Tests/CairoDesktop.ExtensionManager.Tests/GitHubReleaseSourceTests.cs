using CairoDesktop.ExtensionManager.Packaging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CairoDesktop.ExtensionManager.Tests
{
    public class GitHubReleaseSourceTests
    {
        private const string RepositoryUrl = "https://api.github.com/repos/owner/repo";
        private const string LatestReleaseUrl = RepositoryUrl + "/releases/latest";
        private const string AssetUrl = "https://github.com/owner/repo/releases/download/v1/Example.zip";

        private static readonly RepositoryReference Repository = new RepositoryReference("owner", "repo");

        private readonly FakeHandler _handler = new FakeHandler();
        private readonly GitHubReleaseSource _source;

        public GitHubReleaseSourceTests()
        {
            _source = new GitHubReleaseSource(_handler);
        }

        [Fact]
        public async Task ReadsLatestRelease()
        {
            _handler.Responses[LatestReleaseUrl] = (HttpStatusCode.OK, $@"{{ ""tag_name"": ""v1"", ""assets"": [
                {{ ""name"": ""Example.zip"", ""browser_download_url"": ""{AssetUrl}"", ""digest"": ""sha256:ABC"" }},
                {{ ""name"": ""Old.zip"", ""browser_download_url"": ""{AssetUrl}"", ""digest"": null }} ] }}");

            Release release = await _source.GetLatestReleaseAsync(Repository, default);

            Assert.Equal("v1", release.Tag);
            Assert.Equal("Example.zip", release.Assets[0].Name);
            Assert.Equal(AssetUrl, release.Assets[0].DownloadUrl);
            Assert.Equal("ABC", release.Assets[0].Sha256);
            Assert.Null(release.Assets[1].Sha256);
        }

        [Fact]
        public async Task DistinguishesMissingReleaseFromMissingRepository()
        {
            await AssertError(ExtensionError.RepositoryNotFound, () => _source.GetLatestReleaseAsync(Repository, default));

            _handler.Responses[RepositoryUrl] = (HttpStatusCode.OK, "{}");
            await AssertError(ExtensionError.NoRelease, () => _source.GetLatestReleaseAsync(Repository, default));
        }

        [Theory]
        [InlineData(HttpStatusCode.Forbidden, ExtensionError.RateLimited)]
        [InlineData((HttpStatusCode)429, ExtensionError.RateLimited)]
        [InlineData(HttpStatusCode.InternalServerError, ExtensionError.NetworkFailure)]
        public async Task ExplainsFailedRequest(HttpStatusCode status, ExtensionError expected)
        {
            _handler.Responses[LatestReleaseUrl] = (status, "");

            await AssertError(expected, () => _source.GetLatestReleaseAsync(Repository, default));
        }

        [Fact]
        public async Task ExplainsFailedConnection()
        {
            _handler.Exception = new HttpRequestException("offline");

            await AssertError(ExtensionError.NetworkFailure, () => _source.GetLatestReleaseAsync(Repository, default));
        }

        [Fact]
        public async Task DoesNotHideCancellation()
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _source.GetLatestReleaseAsync(Repository, new CancellationToken(true)));
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824", true)]
        [InlineData("0000000000000000000000000000000000000000000000000000000000000000", false)]
        public async Task VerifiesDownload(string sha256, bool isValid)
        {
            _handler.Responses[AssetUrl] = (HttpStatusCode.OK, "hello");
            var asset = new ReleaseAsset { Name = "Example.zip", DownloadUrl = AssetUrl, Sha256 = sha256 };
            string path = Path.GetTempFileName();

            try
            {
                if (isValid)
                {
                    await _source.DownloadAsync(asset, path, default);
                    Assert.Equal("hello", File.ReadAllText(path));
                }
                else
                {
                    await AssertError(ExtensionError.CorruptDownload, () => _source.DownloadAsync(asset, path, default));
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static async Task AssertError(ExtensionError expected, Func<Task> action)
        {
            Assert.Equal(expected, (await Assert.ThrowsAsync<ExtensionException>(action)).Error);
        }

        private class FakeHandler : HttpMessageHandler
        {
            public Dictionary<string, (HttpStatusCode status, string content)> Responses { get; } = new Dictionary<string, (HttpStatusCode, string)>();

            public Exception Exception { get; set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (Exception != null)
                {
                    throw Exception;
                }

                var (status, content) = Responses.TryGetValue(request.RequestUri.ToString(), out var response) ? response : (HttpStatusCode.NotFound, "");
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(content) });
            }
        }
    }
}
