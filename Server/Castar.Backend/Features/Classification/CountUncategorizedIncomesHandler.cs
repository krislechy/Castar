using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Features.Incomes;
using static Castar.Backend.Features.Shared.FeatureResults;
using static Castar.Backend.Features.Classification.ClassificationRules;

namespace Castar.Backend.Features.Classification;

public sealed class CountUncategorizedIncomesHandler
{
    private readonly IncomeClassification _classification;

    public CountUncategorizedIncomesHandler(IncomeClassification classification)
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

        return Ok(new ClassificationCountDto(await _classification.CountUncategorizedAsync(first, endExclusive, token)));
    }
}
