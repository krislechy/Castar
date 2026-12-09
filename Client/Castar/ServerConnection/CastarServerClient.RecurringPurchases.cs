using Castar.Api;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient
{
    private const string RecurringPurchasesPath = "api/recurring-purchases";

    private const string RecurringNotificationsPath = RecurringPurchasesPath + "/notifications";

    internal Task<RecurringPurchaseDto[]> GetRecurringPurchasesAsync(CancellationToken token) =>
        SendAsync<RecurringPurchaseDto[]>(HttpMethod.Get, RecurringPurchasesPath, cancellationToken: token);

    internal async Task<bool?> GetRecurringPurchaseNotificationsAsync(CancellationToken token)
    {
        try
        {
            return (await SendAsync<RecurringPurchaseNotificationsDto>(HttpMethod.Get, RecurringNotificationsPath,
                cancellationToken: token).ConfigureAwait(false)).Enabled;
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        {
            return null;
        }
    }

    internal async Task<bool> SaveRecurringPurchaseNotificationsAsync(bool enabled, CancellationToken token) =>
        (await SendAsync<RecurringPurchaseNotificationsDto>(HttpMethod.Put, RecurringNotificationsPath,
            new RecurringPurchaseNotificationsDto(enabled), token, readProblemDetails: true).ConfigureAwait(false)).Enabled;

    internal Task<RecurringPurchaseDto> SaveRecurringPurchaseAsync(RecurringPurchaseWriteDto schedule,
        RecurringPurchaseDto? existing, CancellationToken token) =>
        existing is null
            ? SendAsync<RecurringPurchaseDto>(HttpMethod.Post, RecurringPurchasesPath, schedule, token, readProblemDetails: true)
            : SendAsync<RecurringPurchaseDto>(HttpMethod.Put, RecurringPurchasePath(existing), schedule, token, readProblemDetails: true);

    internal Task<RecurringPurchaseDto> ChangeRecurringPurchaseAsync(RecurringPurchaseDto schedule, string action,
        CancellationToken token) =>
        SendAsync<RecurringPurchaseDto>(HttpMethod.Post, RecurringPurchasePath(schedule, "/" + action),
            cancellationToken: token, readProblemDetails: true);

    internal Task<bool> DeleteRecurringPurchaseAsync(RecurringPurchaseDto schedule, CancellationToken token) =>
        DeleteAsync(RecurringPurchasePath(schedule), token);

    private static string RecurringPurchasePath(RecurringPurchaseDto schedule, string suffix = "") =>
        FormattableString.Invariant($"{RecurringPurchasesPath}/{schedule.Id:D}{suffix}?revision={schedule.Revision}");
}
