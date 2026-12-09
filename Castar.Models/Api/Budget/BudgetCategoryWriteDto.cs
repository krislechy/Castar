namespace Castar.Api;

public sealed record BudgetCategoryWriteDto(string Kind, string Name, string? IconKey = null,
    IReadOnlyList<string>? Tags = null);
