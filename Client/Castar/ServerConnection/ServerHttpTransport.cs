using Castar.Logger;
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

internal sealed class ServerHttpTransport : IDisposable
{
    private readonly HttpClient httpsClient = CreateHttpClient(useProxy: true);
    private readonly HttpClient localClient = CreateHttpClient(useProxy: false);
    private readonly ICLogger? logger;

    internal ServerHttpTransport(ICLogger? logger = null)
    {
        this.logger = logger;
    }

    internal async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        try
        {
            var response = await TransportFor(request).SendAsync(request, token).ConfigureAwait(false);
            if (elapsed.Elapsed >= TimeSpan.FromSeconds(2) || !response.IsSuccessStatusCode)
            {
                logger?.Log<CastarServerClient>(
                    $"HTTP {request.Method} {request.RequestUri!.AbsolutePath}: {(int)response.StatusCode}, {elapsed.ElapsedMilliseconds} мс.",
                    TypeLog.Info);
            }

            return response;
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            // Never log query strings, authorization headers, response content or financial data.
            if (!token.IsCancellationRequested)
            {
                logger?.Log<CastarServerClient>(
                    $"HTTP {request.Method} {request.RequestUri!.AbsolutePath}: {error.GetBaseException().GetType().Name}, {elapsed.ElapsedMilliseconds} мс.",
                    TypeLog.Warning);
            }

            throw;
        }
    }

    internal Task<HttpResponseMessage> SendForStreamingAsync(HttpRequestMessage request, CancellationToken token)
    {
        return TransportFor(request).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    }

    public void Dispose()
    {
        localClient.Dispose();
        httpsClient.Dispose();
    }

    private HttpClient TransportFor(HttpRequestMessage request) =>
        request.RequestUri!.Scheme == Uri.UriSchemeHttp ? localClient : httpsClient;

    private static HttpClient CreateHttpClient(bool useProxy) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip,
        UseProxy = useProxy,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(30),
        MaxResponseContentBufferSize = 32 * 1024 * 1024
    };
}
