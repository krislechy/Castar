namespace Castar.Api;

public sealed record IncomeClassificationWorkDto(Guid IncomeId, long Revision, string Source,
    bool HasHistory, Guid? CategoryId);
