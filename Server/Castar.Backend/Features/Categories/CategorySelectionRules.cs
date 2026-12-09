using Castar.Api;
using Castar.Backend.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Categories;

public static class CategorySelectionRules
{
    public static Task<bool> IsValidCategoryAsync(
        CategorySelectionDto? selection,
        string kind,
        CastarDbContext db,
        CancellationToken token) => selection?.Id is { } categoryId ? db.BudgetCategories.AnyAsync(category => category.Id == categoryId && category.Kind == kind, token) : Task.FromResult(true);
}
