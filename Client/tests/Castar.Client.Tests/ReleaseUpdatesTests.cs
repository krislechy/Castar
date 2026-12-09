using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Castar.Updates;

namespace Castar.Client.Tests;

internal static class ReleaseUpdatesTests
{
    internal static async Task RunAsync()
    {
        const string packageName = "Castar-Test.zip";
        const string packageUrl = "https://github.com/krislechy/Castar/releases/download/v1.2.3/" + packageName;
        var payload = new byte[] { 1, 2, 3, 4 };
        var digest = Convert.ToHexString(SHA256.HashData(payload));
        var release = JsonSerializer.Serialize(new
        {
            tag_name = "v1.2.3",
            assets = new[]
            {
                new { name = packageName, state = "uploaded", size = payload.Length, browser_download_url = packageUrl, digest = "sha256:" + digest }
            }
        });

        using var service = new GitHubReleaseAssetService(packageName, new Version(1, 2, 2),
            new ReleaseHandler(release, packageUrl, payload));
        var update = await service.CheckAsync().ConfigureAwait(false);
        if (update?.Version != new Version(1, 2, 3))
        {
            throw new InvalidOperationException("The updates client did not load the expected GitHub release.");
        }

        var directory = Directory.CreateTempSubdirectory("Castar-UpdateTest-");
        var existing = Path.Combine(directory.FullName, "package.download");
        await File.WriteAllTextAsync(existing, "another download").ConfigureAwait(false);
        var package = await service.DownloadAsync(update, destinationDirectory: directory.FullName).ConfigureAwait(false);
        var downloaded = await File.ReadAllBytesAsync(package).ConfigureAwait(false);
        if (!downloaded.SequenceEqual(payload) || !File.Exists(existing)
            || directory.EnumerateFiles(".*.download").Any())
        {
            throw new InvalidOperationException("The update download damaged a separate file or left a temporary file.");
        }

        File.Delete(package);
        File.Delete(existing);
        directory.Delete();
        Console.WriteLine("PASS updater uses the Castar repository and owns only its temporary download");
    }

    private sealed class ReleaseHandler : HttpMessageHandler
    {
        private readonly string release;
        private readonly string packageUrl;
        private readonly byte[] payload;

        internal ReleaseHandler(string release, string packageUrl, byte[] payload)
        {
            this.release = release;
            this.packageUrl = packageUrl;
            this.payload = payload;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpContent content = request.RequestUri?.AbsoluteUri switch
            {
                "https://api.github.com/repos/krislechy/Castar/releases/latest" => new StringContent(release),
                var address when address == packageUrl => new ByteArrayContent(payload),
                _ => throw new InvalidOperationException("Unexpected release endpoint.")
            };

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
