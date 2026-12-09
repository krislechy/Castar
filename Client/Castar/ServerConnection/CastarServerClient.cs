using Castar.Api;
using Castar.Logger;
using Castar.Models.DataBase;
using Castar.Settings;
using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient : IDisposable
{
    internal const string ConnectionNotEstablished = "Соединение с сервером не установлено.";

    private readonly ClientSettings settings;
    private readonly ServerHttpTransport transport;
    private long statisticsFinancialRevision;

    public CastarServerClient(ClientSettings settings)
        : this(settings, new ServerHttpTransport())
    {
    }

    public CastarServerClient(ClientSettings settings, ICLogger logger)
        : this(settings, new ServerHttpTransport(logger))
    {
    }

    private CastarServerClient(ClientSettings settings, ServerHttpTransport transport)
    {
        this.settings = settings;
        this.transport = transport;
    }

    internal Func<DateTimeOffset?, Task>? FinancialMutationAsync
    {
        get; set;
    }

    // An opaque cache partition; never expose the API credential in keys or diagnostics.
    internal string StatisticsCacheIdentity
    {
        get
        {
            var connection = settings.ServerConnection;
            var identity = connection.ServerUrl + "\n" + connection.ProtectedApiKey + "\n"
                + settings.DisplayTimeZone.ToSerializedString();
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(identity)));
        }
    }

    internal string StatisticsCacheScope => StatisticsCacheIdentity + ":" +
        Interlocked.Read(ref statisticsFinancialRevision).ToString(CultureInfo.InvariantCulture);

    internal event EventHandler? ConnectionChanged
    {
        add => settings.ConnectionChanged += value;
        remove => settings.ConnectionChanged -= value;
    }

    public static Uri ParseServerUrl(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && !(uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp))
            || string.IsNullOrEmpty(uri.Host)
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new ArgumentException("Укажите HTTPS-адрес Castar Server. Для локального сервера доступен HTTP.");
        }
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    internal static bool IsConnectionError(Exception error) =>
        error is ArgumentException or HttpRequestException or OperationCanceledException or JsonException;

    internal static string DescribeConnectionFailure(Exception error, Uri? server = null)
    {
        var detail = DescribeError(error, server);
        return detail == ConnectionNotEstablished ? detail : $"{ConnectionNotEstablished} {detail}";
    }

    internal static string DescribeError(Exception error, Uri? server = null) => error switch
    {
        ArgumentException => error.Message,
        HttpRequestException requestError => DescribeRequestError(requestError, server),
        OperationCanceledException { InnerException: TimeoutException } => "Истекло время ожидания ответа сервера.",
        OperationCanceledException => "Запрос отменён.",
        JsonException => "Ответ сервера имеет неверный формат.",
        _ => "Не удалось получить ответ Castar Server. Проверьте адрес и доступность сервера."
    };

    private static string DescribeRequestError(HttpRequestException error, Uri? server)
    {
        var message = error.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => "Не удалось найти сервер по имени. Проверьте адрес и DNS.",
            HttpRequestError.SecureConnectionError => "Сбой TLS. Проверьте HTTPS-адрес и сертификат сервера.",
            HttpRequestError.ProxyTunnelError => "Прокси не установил соединение с сервером.",
            HttpRequestError.ResponseEnded => "Соединение оборвалось до получения полного ответа.",
            HttpRequestError.InvalidResponse or HttpRequestError.HttpProtocolError or HttpRequestError.VersionNegotiationError =>
                "Сервер вернул некорректный ответ HTTP. Проверьте адрес и протокол.",
            HttpRequestError.ConfigurationLimitExceeded => "Ответ сервера превышает допустимый размер.",
            _ when error.StatusCode is not null => error.Message,
            _ => DescribeTransportError(error, server)
        };

        return error.StatusCode is { } status ? $"{message.TrimEnd('.')} (HTTP {(int)status})." : message;
    }

    private static string DescribeTransportError(HttpRequestException error, Uri? server)
    {
        return (error.GetBaseException() as SocketException)?.SocketErrorCode switch
        {
            SocketError.ConnectionRefused when server is { IsLoopback: true } =>
                $"На порте {server.Port} нет соединения. Проверьте, что Castar Server запущен.",
            SocketError.ConnectionRefused => "Сервер отклонил TCP-подключение. Проверьте адрес и порт.",
            SocketError.TimedOut => "Истекло время ожидания TCP-подключения.",
            SocketError.NetworkUnreachable or SocketError.HostUnreachable or SocketError.NetworkDown =>
                "Сервер недоступен по сети. Проверьте подключение.",
            SocketError.ConnectionReset or SocketError.ConnectionAborted => "TCP-соединение оборвалось.",
            _ when error.HttpRequestError == HttpRequestError.ConnectionError => "Не удалось установить TCP-соединение с сервером.",
            _ => "Не удалось получить ответ Castar Server. Проверьте адрес и доступность сервера."
        };
    }

    public async Task TestConnectionAsync(Uri server, string apiKey, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Get, server, apiKey, "api/status");
        using var response = await transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
        var status = await ReadResponseAsync<ServerStatus>(response, cancellationToken);
        if (status.ApiVersion != 1)
        {
            throw new HttpRequestException("Версия API Castar Server не поддерживается.", null, response.StatusCode);
        }
    }

    private static bool MissingRoute(HttpRequestException error) =>
        error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed;

    public (DateTime StartUtc, DateTime EndUtc) GetUtcPeriod(DateTime start, DateTime finish)
    {
        var last = PeriodBoundary(finish, -1);
        return (PeriodBoundary(start, 1), last == DateTime.MaxValue ? last : last.AddTicks(1));
    }

    private static string ExclusiveUtcRange(DateTime first, DateTime last) =>
        $"startUtc={Format(first)}&endExclusiveUtc={Format(last)}";

    private static string Format(DateTime value) =>
        Uri.EscapeDataString(value.ToString("O", CultureInfo.InvariantCulture));

    private string DateQuery(DateTime start, DateTime finish)
    {
        var first = PeriodBoundary(start, 1);
        var last = PeriodBoundary(finish, -1);
        return $"start={Format(BudgetTime.InZone(first, BudgetTime.Belgrade))}&finish={Format(BudgetTime.InZone(last, BudgetTime.Belgrade))}" +
            $"&startUtc={Format(first)}&finishUtc={Format(last)}";
    }

    private DateTime PeriodBoundary(DateTime local, int direction)
    {
        if (local == DateTime.MinValue || local == DateTime.MaxValue)
        {
            return BudgetTime.AsUtc(local);
        }

        var zone = settings.DisplayTimeZone;
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(direction);
        }

        if (direction < 0 && zone.IsAmbiguousTime(local))
        {
            return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Min()).UtcDateTime;
        }

        return BudgetTime.FromLocal(local, zone);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? payload = null,
        CancellationToken cancellationToken = default, bool readProblemDetails = false,
        Action<HttpResponseMessage>? observeResponse = null) where T : class
    {
        var connection = settings.ServerConnection;
        using var request = CreateRequest(method, ParseServerUrl(connection.ServerUrl), connection.ApiKey, path);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload);
        }

        using var response = await transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, readProblemDetails, cancellationToken).ConfigureAwait(false);
        if (connection == settings.ServerConnection)
        {
            await MarkFinancialMutationAsync(method, path, response).ConfigureAwait(false);
        }

        observeResponse?.Invoke(response);
        return await ReadResponseAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, bool readProblemDetails,
        CancellationToken cancellationToken)
    {
        if (readProblemDetails && (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict) &&
            response.Content.Headers.ContentType?.MediaType == "application/problem+json")
        {
            ServerSettingsProblem? problem;
            try
            {
                problem = await response.Content.ReadFromJsonAsync<ServerSettingsProblem>(cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                EnsureSuccess(response);
                return;
            }
            if (!string.IsNullOrWhiteSpace(problem?.Detail))
            {
                throw new HttpRequestException(problem.Detail, null, response.StatusCode);
            }
        }
        EnsureSuccess(response);
    }

    private sealed record ServerSettingsProblem(string? Detail);

    private static async Task<T> ReadResponseAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken = default)
        where T : class
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false)
                ?? throw new HttpRequestException("Сервер вернул пустой ответ.", null, response.StatusCode);
        }
        catch (JsonException error)
        {
            throw new HttpRequestException("Ответ сервера имеет неверный формат.", error, response.StatusCode);
        }
    }

    private Task<bool> DeleteAsync(string path, CancellationToken cancellationToken = default) =>
        SendMutationAsync(HttpMethod.Delete, path, cancellationToken);

    private async Task<bool> SendMutationAsync(HttpMethod method, string path, CancellationToken cancellationToken,
        object? payload = null, bool modifiesAmounts = true)
    {
        var connection = settings.ServerConnection;
        using var request = CreateRequest(method, ParseServerUrl(connection.ServerUrl), connection.ApiKey, path);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload);
        }

        using var response = await transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await EnsureSuccessAsync(response, readProblemDetails: payload is not null, cancellationToken).ConfigureAwait(false);
        if (modifiesAmounts && connection == settings.ServerConnection)
        {
            await MarkFinancialMutationAsync(method, path, response).ConfigureAwait(false);
        }

        return true;
    }

    private async Task MarkFinancialMutationAsync(HttpMethod method, string path, HttpResponseMessage response)
    {
        if (method != HttpMethod.Post && method != HttpMethod.Put && method != HttpMethod.Delete)
        {
            return;
        }

        var route = path.Split('?', 2)[0];
        if (route is "api/purchases/classification/queue" or "api/incomes/classification/queue")
        {
            return;
        }

        if (route is "api/incomes" or "api/purchases"
            || route.StartsWith("api/incomes/", StringComparison.Ordinal)
            || route.StartsWith("api/purchases/", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref statisticsFinancialRevision);
            if (FinancialMutationAsync is { } changed)
            {
                var affected = response.Headers.TryGetValues(BudgetEvents.AffectedFromHeader, out var values)
                    && DateTimeOffset.TryParseExact(values.FirstOrDefault(), "O", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date) ? date : (DateTimeOffset?)null;
                await changed(affected).ConfigureAwait(false);
            }
        }
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri server, string apiKey, string path)
    {
        if (apiKey.Length < 32 || apiKey.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException(ConnectionNotEstablished);
        }

        var request = new HttpRequestMessage(method, new Uri(server, path))
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", apiKey) }
        };
        if (path.StartsWith("api/purchases", StringComparison.Ordinal) || path.StartsWith("api/recurring-purchases", StringComparison.Ordinal))
        {
            request.Headers.Add("X-Castar-Item-Currency", "1");
        }

        return request;
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Сервер отклонил ключ API.",
            HttpStatusCode.Forbidden => "Сервер отказал в доступе.",
            HttpStatusCode.BadRequest => "Сервер отклонил данные. Проверьте заполненные поля.",
            HttpStatusCode.NotFound => "Запись или путь API не найдены.",
            HttpStatusCode.Conflict => "Изменение конфликтует с данными на сервере.",
            HttpStatusCode.ServiceUnavailable => "Сервер временно недоступен.",
            _ when (int)response.StatusCode is >= 300 and < 400 => "Сервер перенаправил запрос. Укажите конечный адрес.",
            _ => "Сервер вернул ошибку."
        };
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    private DateTime ReadSelectedTime(DateTime local)
    {
        if (settings.DisplayTimeZone.IsInvalidTime(DateTime.SpecifyKind(local, DateTimeKind.Unspecified)))
        {
            throw new HttpRequestException("Это время пропущено при переводе часов. Укажите другое время.");
        }

        return BudgetTime.FromLocal(local, settings.DisplayTimeZone);
    }

    internal DateTime? DisplayOperationDate(DateTime? belgrade, DateTimeOffset? utc)
    {
        if (utc is { } instant)
        {
            return BudgetTime.InZone(instant.UtcDateTime, settings.DisplayTimeZone);
        }

        return belgrade is { } date
            ? BudgetTime.InZone(ReadLegacyDate(date), settings.DisplayTimeZone)
            : null;
    }

    private static DateTime ReadLegacyDate(DateTime date) => date.Kind == DateTimeKind.Utc
        ? date : BudgetTime.FromLocal(date, BudgetTime.Belgrade);

    private sealed record ServerStatus(int ApiVersion);

    public void Dispose()
    {
        transport.Dispose();
    }
}
