using System.Globalization;
using Castar.Api;
using Castar.Backend.Features.Classification;

namespace Castar.Server;

public static partial class CastarEndpoints
{
    private static async Task<IResult> CountUncategorizedPurchases(CountUncategorizedPurchasesHandler handler,
        CancellationToken token, DateTimeOffset? startUtc = null, DateTimeOffset? endExclusiveUtc = null) =>
        (await handler.HandleAsync(token, startUtc, endExclusiveUtc)).ToHttp();

    private static async Task<IResult> QueueUncategorizedPurchaseItems(QueueUncategorizedPurchasesHandler handler,
        CancellationToken token, DateTimeOffset? startUtc = null, DateTimeOffset? endExclusiveUtc = null) =>
        (await handler.HandleAsync(token, startUtc, endExclusiveUtc)).ToHttp();

    private static async Task<IResult> GetPendingPurchaseClassification(GetPendingPurchaseClassificationHandler handler,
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

    private static async Task<IResult> ApplyPurchaseClassification(Guid purchaseId, long revision,
        PurchaseClassificationWriteDto input, ApplyPurchaseClassificationHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, revision, input, token)).ToHttp();

    private static async Task<IResult> ReclassifyPurchase(Guid purchaseId, long revision,
        PurchaseClassificationWriteDto input, ApplyPurchaseClassificationHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(purchaseId, revision, input, token, reclassify: true)).ToHttp();
}
