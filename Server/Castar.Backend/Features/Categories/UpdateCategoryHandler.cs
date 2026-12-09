using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Shared.FeatureResults;

namespace Castar.Backend.Features.Categories;

public sealed class UpdateCategoryHandler
{
    private readonly CastarDbContext _db;
    private readonly IBudgetEvents _events;

    public UpdateCategoryHandler(CastarDbContext db, IBudgetEvents events)
    {
        _db = db;
        _events = events;
    }

    public async Task<FeatureResult> HandleAsync(Guid id, BudgetCategoryWriteDto input, CancellationToken token)
    {
        var category = await _db.BudgetCategories.SingleOrDefaultAsync(category => category.Id == id, token);
        if (category is null)
        {
            return NotFound();
        }

        if (CategoryRules.Apply(input, category) is { } invalid)
        {
            return invalid;
        }

        try
        {
            await _db.SaveChangesAsync(token);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            return Conflict("Категория уже существует", "Укажите другое название категории.");
        }

        _events.QueueSynchronization(ServerSynchronization.Categories);
        var dto = new BudgetCategoryDto(category.Id, category.Kind, category.Name, category.IconKey, category.Tags);
        return Ok(dto);
    }
}
