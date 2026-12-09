using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Features.Purchases;
using static Castar.Backend.Features.Shared.FeatureResults;
using static Castar.Backend.Features.Classification.ClassificationRules;

namespace Castar.Backend.Features.Classification;

public sealed class QueueUncategorizedPurchasesHandler
{
    private readonly PurchaseClassification _classification;
    private readonly IBudgetEvents _events;

    public QueueUncategorizedPurchasesHandler(PurchaseClassification classification, IBudgetEvents events)
    {
        _classification = classification;
        _events = events;
    }

    public async Task<FeatureResult> HandleAsync(
        CancellationToken token,
        DateTimeOffset? startUtc = null,
        DateTimeOffset? endExclusiveUtc = null)
    {
        if (!TryClassificationRange(startUtc, endExclusiveUtc, out var first, out var endExclusive))
        {
            return Invalid("Укажите допустимый период.");
        }

        var (queued, pending) = await _classification.QueueUncategorizedItemsAsync(token, first, endExclusive);
        if (queued > 0 && first is null)
        {
            _events.QueueSynchronization(ServerSynchronization.PurchaseClassificationRequested);
        }

        return Ok(new PurchaseClassificationQueueDto(queued, pending));
    }
}
