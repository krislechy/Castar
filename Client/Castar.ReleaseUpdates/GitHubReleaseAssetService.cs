using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.Updates;

public sealed class GitHubReleaseAssetService : IDisposable
{
    private const string Repository = "krislechy/Castar";
    private const string ReleaseBase = $"https://github.com/{Repository}/releases";
    private static readonly Uri LatestReleaseUrl = new($"https://api.github.com/repos/{Repository}/releases/latest");
    private readonly string packageName;
    private readonly long maxPackageBytes;
    private readonly HttpClient _client;

    public GitHubReleaseAssetService(string packageName, Version installedVersion, HttpMessageHandler? handler = null,
        long maxPackageBytes = 512L * 1024 * 1024)
    {
        if (packageName.Length == 0 || packageName[0] == '.' ||
            !packageName.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.' or '_'))
        {
            throw new ArgumentException("Invalid release asset name.", nameof(packageName));
        }

        this.packageName = packageName;
        this.maxPackageBytes = maxPackageBytes;
        InstalledVersion = installedVersion;
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Castar", InstalledVersion.ToString()));
    }

    public Version InstalledVersion
    {
        get;
    }

    public async Task<CastarUpdate?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));

        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUrl);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
        using var response = await _client.SendAsync(request, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        Release? release;
        try
        {
            release = await response.Content.ReadFromJsonAsync<Release>(timeout.Token).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("GitHub вернул сведения о выпуске в неожиданном формате.", exception);
        }

        if (release is null)
        {
            throw new InvalidDataException("GitHub вернул пустые сведения о выпуске.");
        }

        var tag = release.TagName;
        if (release.Draft || release.Prerelease || !TryParseReleaseTag(tag, out var version)
            || version <= InstalledVersion)
        {
            return null;
        }

        var package = release.Assets?.Find(asset => asset?.Name == packageName);
        if (package is null || package.State != "uploaded")
        {
            throw new InvalidDataException($"В выпуске GitHub отсутствует архив {packageName}.");
        }

        if (package.Size <= 0 || package.Size > maxPackageBytes
            || !string.Equals(package.BrowserDownloadUrl, PackageUrl(tag).AbsoluteUri, StringComparison.Ordinal)
            || !TryParseDigest(package.Digest, out var digest))
        {
            throw new InvalidDataException("В выпуске GitHub отсутствуют корректные данные для проверки архива обновления.");
        }

        return new CastarUpdate(version, tag, new Uri($"{ReleaseBase}/tag/{tag}"), package.Size, digest);
    }

    public async Task<string> DownloadAsync(CastarUpdate update, CancellationToken cancellationToken = default,
        IProgress<long>? progress = null, string? destinationDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(update);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        using var response = await OpenPackageAsync(PackageUrl(update.TagName), token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long reportedSize && reportedSize != update.SizeBytes)
        {
            throw new InvalidDataException("Размер архива обновления отличается от указанного в выпуске GitHub.");
        }

        var directory = destinationDirectory ?? Directory.CreateTempSubdirectory($"Castar-{update.TagName}-").FullName;
        var temporaryFile = Path.Combine(directory, $".{Guid.NewGuid():N}.download");
        var packageFile = Path.Combine(directory, packageName);
        var ownsTemporaryFile = false;
        try
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var content = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using (var output = new FileStream(temporaryFile, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                ownsTemporaryFile = true;
                var buffer = new byte[64 * 1024];
                long bytesWritten = 0;
                var lastReport = Stopwatch.StartNew();
                progress?.Report(0);
                while (await content.ReadAsync(buffer, token).ConfigureAwait(false) is var count and > 0)
                {
                    bytesWritten += count;
                    if (bytesWritten > update.SizeBytes)
                    {
                        throw new InvalidDataException("Размер архива обновления превышает указанный в выпуске GitHub.");
                    }

                    digest.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    if (lastReport.ElapsedMilliseconds >= 100 || bytesWritten == update.SizeBytes)
                    {
                        progress?.Report(bytesWritten);
                        lastReport.Restart();
                    }
                }

                if (bytesWritten != update.SizeBytes)
                {
                    throw new InvalidDataException("Архив обновления загружен не полностью.");
                }

                await output.FlushAsync(token).ConfigureAwait(false);
            }

            if (!CryptographicOperations.FixedTimeEquals(digest.GetHashAndReset(), Convert.FromHexString(update.Sha256)))
            {
                throw new InvalidDataException("Контрольная сумма SHA-256 архива обновления отличается от указанной в выпуске GitHub.");
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporaryFile, packageFile);
            return packageFile;
        }
        catch
        {
            try
            {
                if (ownsTemporaryFile)
                {
                    File.Delete(temporaryFile);
                }
                if (destinationDirectory is null)
                {
                    Directory.Delete(directory);
                }
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Castar could not clean up an incomplete update download ({0}).",
                    cleanupError.GetType().Name);
            }

            throw;
        }
    }

    private async Task<HttpResponseMessage> OpenPackageAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("application/octet-stream");
            var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                return response;
            }

            using (response)
            {
                if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                    or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                {
                    throw new HttpRequestException("GitHub не вернул архив обновления Castar.", null, response.StatusCode);
                }

                if (response.Headers.Location is not { IsAbsoluteUri: true } location || !IsReleaseAssetsUri(location))
                {
                    throw new InvalidDataException("GitHub вернул неподдерживаемый адрес загрузки архива обновления.");
                }

                uri = location;
            }
        }

        throw new InvalidDataException("GitHub вернул слишком много перенаправлений при загрузке архива обновления.");
    }

    private static bool IsReleaseAssetsUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0
        && (uri.IdnHost is "release-assets.githubusercontent.com" or "objects.githubusercontent.com")
        && (uri.AbsolutePath.StartsWith("/github-production-release-asset/", StringComparison.Ordinal)
            || uri.AbsolutePath.StartsWith("/github-production-release-asset-2e65be/", StringComparison.Ordinal));

    private Uri PackageUrl(string tag) => new($"{ReleaseBase}/download/{tag}/{packageName}");

    private static bool TryParseReleaseTag([NotNullWhen(true)] string? tag, [NotNullWhen(true)] out Version? version)
    {
        if (tag is { Length: > 1 } && tag[0] == 'v' && Version.TryParse(tag.AsSpan(1), out var candidate)
            && candidate.Build >= 0 && candidate.Revision < 0 && tag == $"v{candidate}")
        {
            version = candidate;
            return true;
        }

        version = null;
        return false;
    }

    private static bool TryParseDigest(string? value, out string digest)
    {
        const string prefix = "sha256:";
        if (value is not null && value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var hex = value[prefix.Length..];
            if (hex.Length == 64 && hex.All(Uri.IsHexDigit))
            {
                digest = hex;
                return true;
            }
        }

        digest = string.Empty;
        return false;
    }

    public static Version ReadInstalledVersion(Assembly assembly)
    {
        var informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var numericVersion = informationalVersion?.Split(['+', '-'], 2)[0];
        if (Version.TryParse(numericVersion, out var version) && version.Build >= 0)
        {
            return new Version(version.Major, version.Minor, version.Build);
        }

        version = assembly.GetName().Version ?? new Version(0, 0, 0);
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
    }

    public void Dispose() => _client.Dispose();

    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string? TagName,
        bool Draft,
        bool Prerelease,
        List<ReleaseAsset?>? Assets);

    private sealed record ReleaseAsset(
        string? Name,
        string? State,
        long Size,
        [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl,
        string? Digest);
}
