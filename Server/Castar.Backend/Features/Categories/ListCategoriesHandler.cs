using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Shared.FeatureResults;

namespace Castar.Backend.Features.Categories;

public sealed class ListCategoriesHandler
{
    private readonly CastarDbContext _db;

    public ListCategoriesHandler(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<FeatureResult> HandleAsync(CancellationToken token)
    {
        var categories = await _db.BudgetCategories.AsNoTracking()
            .OrderBy(category => category.Kind)
            .ThenBy(category => category.NormalizedName)
            .Select(category => new BudgetCategoryDto(category.Id, category.Kind, category.Name, category.IconKey, category.Tags))
            .ToArrayAsync(token);
        return Ok(categories.Select(category => category with { IconKey = BudgetCategoryIconKeys.Canonicalize(category.Kind, category.IconKey) })
            .ToArray());
    }
}
