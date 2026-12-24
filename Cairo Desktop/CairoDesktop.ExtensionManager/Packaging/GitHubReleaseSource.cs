using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CairoDesktop.ExtensionManager.Packaging
{
    public class GitHubReleaseSource : IReleaseSource
    {
        private const string ApiUrl = "https://api.github.com";
        private const string Sha256Prefix = "sha256:";
        private const int DownloadBufferSize = 81920;

        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

        private readonly HttpClient _client;

        public GitHubReleaseSource() : this(new HttpClientHandler()) { }

        public GitHubReleaseSource(HttpMessageHandler handler)
        {
            _client = new HttpClient(handler)
            {
                // Requests are limited individually, because this doesn't apply while reading the body of a download
                Timeout = Timeout.InfiniteTimeSpan
            };
            _client.DefaultRequestHeaders.UserAgent.ParseAdd("CairoDesktop");
        }

        public async Task<Release> GetLatestReleaseAsync(RepositoryReference repository, CancellationToken cancellationToken)
        {
            string repositoryUrl = $"{ApiUrl}/repos/{repository.Owner}/{repository.Name}";
            string json = await GetJsonAsync($"{repositoryUrl}/releases/latest", cancellationToken).ConfigureAwait(false);

            if (json == null)
            {
                // Either the repository doesn't exist, or it has no releases
                bool repositoryExists = await GetJsonAsync(repositoryUrl, cancellationToken).ConfigureAwait(false) != null;
                throw new ExtensionException(repositoryExists ? ExtensionError.NoRelease : ExtensionError.RepositoryNotFound, repository.ToString());
            }

            return ParseRelease(json);
        }

        public Task DownloadAsync(ReleaseAsset asset, string destinationPath, CancellationToken cancellationToken)
        {
            return SendAsync(asset.DownloadUrl, DownloadTimeout, cancellationToken, async (response, token) =>
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new ExtensionException(ExtensionError.NetworkFailure, $"{(int)response.StatusCode} {response.ReasonPhrase}");
                }

                using (Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (FileStream destination = File.Create(destinationPath))
                {
                    await source.CopyToAsync(destination, DownloadBufferSize, token).ConfigureAwait(false);
                }

                if (asset.Sha256 != null && !asset.Sha256.Equals(GetSha256(destinationPath), StringComparison.OrdinalIgnoreCase))
                {
                    throw new ExtensionException(ExtensionError.CorruptDownload, asset.Name);
                }

                return true;
            });
        }

        private static Release ParseRelease(string json)
        {
            using (JsonDocument document = JsonDocument.Parse(json))
            {
                var release = new Release { Tag = document.RootElement.GetProperty("tag_name").GetString() };

                foreach (JsonElement asset in document.RootElement.GetProperty("assets").EnumerateArray())
                {
                    string digest = asset.TryGetProperty("digest", out JsonElement element) ? element.GetString() : null;

                    release.Assets.Add(new ReleaseAsset
                    {
                        Name = asset.GetProperty("name").GetString(),
                        DownloadUrl = asset.GetProperty("browser_download_url").GetString(),
                        Sha256 = digest?.StartsWith(Sha256Prefix, StringComparison.OrdinalIgnoreCase) == true ? digest.Substring(Sha256Prefix.Length) : null
                    });
                }

                return release;
            }
        }

        /// <returns>The response, or null if it was not found</returns>
        private Task<string> GetJsonAsync(string url, CancellationToken cancellationToken)
        {
            return SendAsync(url, RequestTimeout, cancellationToken, async (response, token) =>
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                // GitHub uses either status when the hourly limit for the user's IP address is reached
                if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                {
                    throw new ExtensionException(ExtensionError.RateLimited);
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new ExtensionException(ExtensionError.NetworkFailure, $"{(int)response.StatusCode} {response.ReasonPhrase}");
                }

                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            });
        }

        private async Task<T> SendAsync<T>(string url, TimeSpan timeout, CancellationToken cancellationToken, Func<HttpResponseMessage, CancellationToken, Task<T>> read)
        {
            using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutSource.CancelAfter(timeout);

                try
                {
                    using (HttpResponseMessage response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token).ConfigureAwait(false))
                    {
                        // .NET Framework doesn't observe cancellation while reading a response, but does fail if it is disposed
                        using (timeoutSource.Token.Register(response.Dispose))
                        {
                            return await read(response, timeoutSource.Token).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception e) when (!(e is ExtensionException) && !cancellationToken.IsCancellationRequested &&
                    (e is HttpRequestException || timeoutSource.IsCancellationRequested || (e is IOException && e.InnerException != null)))
                {
                    throw new ExtensionException(ExtensionError.NetworkFailure, (e.InnerException ?? e).Message, e);
                }
            }
        }

        private static string GetSha256(string path)
        {
            using (var sha256 = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                return string.Concat(sha256.ComputeHash(stream).Select(b => b.ToString("x2")));
            }
        }
    }
}
