using Castar.Api;
using System;

namespace Castar.Contents;

internal sealed record IncomeCategoryGroup(Guid Id, BudgetCategoryDto? Category)
{
    internal static IncomeCategoryGroup Uncategorized { get; } = new(Guid.Empty, null);
    public string Label => Category?.Name ?? (Id == Guid.Empty ? "Без категории" : "Категория недоступна");
    public string? IconKey => Category?.IconKey;
    public override string ToString() => Label;
}
