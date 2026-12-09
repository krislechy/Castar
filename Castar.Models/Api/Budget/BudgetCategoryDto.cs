namespace Castar.Api;

public sealed record BudgetCategoryDto(Guid Id, string Kind, string Name, string? IconKey = null,
    IReadOnlyList<string>? Tags = null);
