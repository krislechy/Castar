using Castar.Api;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient
{
    internal Task<(PurchaseClassificationWorkDto[] Work, int? Remaining)> GetPendingPurchaseClassificationAsync(
        bool includeCount, CancellationToken token, DateTime? startUtc = null, DateTime? endUtc = null) =>
        GetPendingClassificationAsync<PurchaseClassificationWorkDto>(BudgetEvents.Purchase, includeCount, token, startUtc, endUtc);

    internal Task<(IncomeClassificationWorkDto[] Work, int? Remaining)> GetPendingIncomeClassificationAsync(
        bool includeCount, CancellationToken token, DateTime? startUtc = null, DateTime? endUtc = null) =>
        GetPendingClassificationAsync<IncomeClassificationWorkDto>(BudgetEvents.Income, includeCount, token, startUtc, endUtc);

    private async Task<(T[] Work, int? Remaining)> GetPendingClassificationAsync<T>(string kind,
        bool includeCount, CancellationToken token, DateTime? startUtc, DateTime? endUtc)
    {
        int? remaining = null;
        var path = $"{ClassificationPath(kind)}/pending?limit=100";
        if (includeCount)
        {
            path += "&includeCount=true";
        }

        if (startUtc is { } first && endUtc is { } last)
        {
            path += "&" + ExclusiveUtcRange(first, last);
        }

        var work = await SendAsync<T[]>(HttpMethod.Get, path, cancellationToken: token,
            observeResponse: includeCount ? response =>
            {
                if (response.Headers.TryGetValues("X-Castar-Classification-Pending", out var values)
                    && int.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
                {
                    remaining = count;
                }
            }
        : null).ConfigureAwait(false);
        return (work, remaining);
    }

    internal Task<PurchaseClassificationQueueDto> QueueClassificationAsync(string kind, CancellationToken token,
        DateTime startUtc, DateTime endUtc) => SendAsync<PurchaseClassificationQueueDto>(HttpMethod.Post,
        $"{ClassificationPath(kind)}/queue?{ExclusiveUtcRange(startUtc, endUtc)}",
        cancellationToken: token, readProblemDetails: true);

    public async Task<int> GetClassificationCountAsync(string kind, DateTime startUtc, DateTime endUtc,
        CancellationToken token) => (await SendAsync<ClassificationCountDto>(HttpMethod.Get,
            $"{ClassificationPath(kind)}/count?{ExclusiveUtcRange(startUtc, endUtc)}", cancellationToken: token)
            .ConfigureAwait(false)).Count;

    internal async Task<(int Purchases, int Incomes)?> GetUncategorizedCountsAsync(DateTime start, DateTime finish,
        CancellationToken token)
    {
        var period = GetUtcPeriod(start, finish);
        var purchases = GetClassificationCountAsync(BudgetEvents.Purchase, period.StartUtc, period.EndUtc, token);
        var incomes = GetClassificationCountAsync(BudgetEvents.Income, period.StartUtc, period.EndUtc, token);
        try
        {
            await Task.WhenAll(purchases, incomes).ConfigureAwait(false);
            return (await purchases.ConfigureAwait(false), await incomes.ConfigureAwait(false));
        }
        catch (HttpRequestException error) when (MissingRoute(error) && !token.IsCancellationRequested)
        {
            return null;
        }
    }

    private static string ClassificationPath(string kind) => kind switch
    {
        BudgetEvents.Purchase => "api/purchases/classification",
        BudgetEvents.Income => "api/incomes/classification",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal Task<bool> ApplyPurchaseClassificationAsync(Guid purchaseId, long revision,
        IReadOnlyList<PurchaseClassificationResultDto> items, CancellationToken token) =>
        SendMutationAsync(HttpMethod.Post, FormattableString.Invariant($"api/purchases/{purchaseId:D}/classification?revision={revision}"),
            token, new PurchaseClassificationWriteDto(items), modifiesAmounts: false);

    internal Task<bool> ApplyPurchaseReclassificationAsync(Guid purchaseId, long revision,
        IReadOnlyList<PurchaseClassificationResultDto> items, CancellationToken token) =>
        SendMutationAsync(HttpMethod.Post, FormattableString.Invariant($"api/purchases/{purchaseId:D}/reclassification?revision={revision}"),
            token, new PurchaseClassificationWriteDto(items), modifiesAmounts: false);

    internal Task<bool> ApplyIncomeClassificationAsync(Guid incomeId, long revision, Guid? categoryId,
        CancellationToken token) => SendMutationAsync(HttpMethod.Post,
            FormattableString.Invariant($"api/incomes/{incomeId:D}/classification?revision={revision}"),
            token, new CategorySelectionDto(categoryId), modifiesAmounts: false);
}
