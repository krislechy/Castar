using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Castar.Models.DataBase;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Shared.FeatureResults;

namespace Castar.Backend.Features.Categories;

public sealed class CreateCategoryHandler
{
    private readonly CastarDbContext _db;
    private readonly IBudgetEvents _events;

    public CreateCategoryHandler(CastarDbContext db, IBudgetEvents events)
    {
        _db = db;
        _events = events;
    }

    public async Task<FeatureResult> HandleAsync(BudgetCategoryWriteDto input, CancellationToken token)
    {
        var category = new BudgetCategory
        {
            Kind = input.Kind
        };
        if (CategoryRules.Apply(input, category) is { } invalid)
        {
            return invalid;
        }

        _db.BudgetCategories.Add(category);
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
        return new FeatureResult(FeatureOutcome.Created, dto);
    }
}
