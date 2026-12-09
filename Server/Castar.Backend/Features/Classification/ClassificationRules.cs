namespace Castar.Backend.Features.Classification;

internal static class ClassificationRules
{
    internal const int ClassificationBatchLimit = 250;
    internal const int PurchaseReclassificationLimit = 5_000;
    internal static bool TryClassificationRange(
        DateTimeOffset? startUtc,
        DateTimeOffset? endExclusiveUtc,
        out DateTime? first,
        out DateTime? endExclusive)
    {
        first = startUtc?.UtcDateTime;
        endExclusive = endExclusiveUtc?.UtcDateTime;
        return first is null && endExclusive is null || first < endExclusive;
    }
}
