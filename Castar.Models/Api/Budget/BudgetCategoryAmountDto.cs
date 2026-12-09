namespace Castar.Api;

public sealed record BudgetCategoryAmountDto(bool IsIncome, Guid? CategoryId, string? Currency, decimal Amount,
    DateOnly? RateDate, long OperationCount);
