namespace Castar.Backend.Features.Incomes;

public sealed record PendingIncomeClassification(Guid IncomeId, long Revision, string Source, bool HasHistory, Guid? CategoryId);
