using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Features.Purchases;
using static Castar.Backend.Features.Shared.FeatureResults;
using static Castar.Backend.Features.Classification.ClassificationRules;

namespace Castar.Backend.Features.Classification;

public sealed class CountUncategorizedPurchasesHandler
{
    private readonly PurchaseClassification _classification;

    public CountUncategorizedPurchasesHandler(PurchaseClassification classification)
    {
        _classification = classification;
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

        return Ok(new ClassificationCountDto(await _classification.CountUncategorizedPurchasesAsync(first, endExclusive, token)));
    }
}
