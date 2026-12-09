using System.Globalization;
using Castar.Api;
using Castar.Backend.Features.Classification;

namespace Castar.Server;

public static partial class CastarEndpoints
{
    private static async Task<IResult> CountUncategorizedIncomes(CountUncategorizedIncomesHandler handler,
        CancellationToken token, DateTimeOffset? startUtc = null, DateTimeOffset? endExclusiveUtc = null) =>
        (await handler.HandleAsync(token, startUtc, endExclusiveUtc)).ToHttp();

    private static async Task<IResult> QueueUncategorizedIncomes(QueueUncategorizedIncomesHandler handler,
        CancellationToken token, DateTimeOffset? startUtc = null, DateTimeOffset? endExclusiveUtc = null) =>
        (await handler.HandleAsync(token, startUtc, endExclusiveUtc)).ToHttp();

    private static async Task<IResult> GetPendingIncomeClassification(GetPendingIncomeClassificationHandler handler,
        HttpResponse response, CancellationToken token, int limit = 100, bool includeCount = false,
        DateTimeOffset? startUtc = null, DateTimeOffset? endExclusiveUtc = null)
    {
        var batch = await handler.HandleAsync(token, limit, includeCount, startUtc, endExclusiveUtc);
        if (batch.PendingCount is { } count)
        {
            response.Headers["X-Castar-Classification-Pending"] = count.ToString(CultureInfo.InvariantCulture);
        }
        return batch.Result.ToHttp();
    }

    private static async Task<IResult> ApplyIncomeClassification(Guid id, long revision, CategorySelectionDto input,
        ApplyIncomeClassificationHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(id, revision, input, token)).ToHttp();
}
