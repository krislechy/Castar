using Castar.Extensions;
using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Models.DataBase;
using static Castar.Backend.Features.Shared.FeatureResults;

namespace Castar.Backend.Features.Categories;

internal static class CategoryRules
{
    internal const int CategoryNameLength = 100;
    internal static FeatureResult? Apply(BudgetCategoryWriteDto input, BudgetCategory category)
    {
        if (input.Kind is not (BudgetEvents.Income or BudgetEvents.Purchase) || category.Kind != input.Kind)
        {
            return Invalid("Выберите категории доходов или расходов.");
        }

        var name = input.Name?.Trim().Normalize();
        if (string.IsNullOrEmpty(name) || name.Length > CategoryNameLength)
        {
            return Invalid($"Укажите название категории длиной до {CategoryNameLength} символов.");
        }

        var requestedIcon = input.IconKey.TrimToNull();
        var icon = BudgetCategoryIconKeys.Canonicalize(input.Kind, requestedIcon);
        if (requestedIcon is not null && icon is null)
        {
            return Invalid("Выберите значок из списка.");
        }

        if (input.Tags is { } tags)
        {
            if (NormalizeCategoryTags(tags, out var normalized) is { } tagError)
            {
                return Invalid(tagError);
            }

            category.Tags = normalized;
        }

        category.Name = name;
        category.NormalizedName = name.ToUpperInvariant();
        category.IconKey = icon;
        return null;
    }

    internal static string? NormalizeCategoryTags(IReadOnlyList<string> tags, out string[] normalized)
    {
        normalized = [];
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var values = new List<string>();
        foreach (var tag in tags)
        {
            var value = tag?.Trim().Normalize();
            if (string.IsNullOrEmpty(value) || value.Length > BudgetCategoryTagLimits.MaxLength || value.Any(char.IsControl))
            {
                return $"Укажите непустой тег длиной до {BudgetCategoryTagLimits.MaxLength} символов без переноса строки.";
            }

            if (!unique.Add(value))
            {
                continue;
            }

            if (values.Count == BudgetCategoryTagLimits.MaxCount)
            {
                return $"Для категории можно задать не более {BudgetCategoryTagLimits.MaxCount} тегов.";
            }

            values.Add(value);
        }

        normalized = values.ToArray();
        return null;
    }
}
