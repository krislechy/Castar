using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Shared.FeatureResults;

namespace Castar.Backend.Features.Categories;

public sealed class DeleteCategoryHandler
{
    private readonly CastarDbContext _db;
    private readonly IBudgetEvents _events;

    public DeleteCategoryHandler(CastarDbContext db, IBudgetEvents events)
    {
        _db = db;
        _events = events;
    }

    public async Task<FeatureResult> HandleAsync(Guid id, CancellationToken token)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(token);
        var category = _db.BudgetCategories.Where(category => category.Id == id);
        if (!await category.AnyAsync(token))
        {
            return NotFound();
        }

        var purchases = _db.Purchases.Where(purchase => purchase.Items.Any(item => item.BudgetCategoryId == id));
        var incomes = _db.Incomes.Where(income => income.CategoryId == id);
        if (await purchases.AnyAsync(purchase => purchase.Revision == long.MaxValue, token) || await incomes.AnyAsync(income => income.CategoryRevision == long.MaxValue, token))
        {
            return new FeatureResult(FeatureOutcome.Conflict, Detail: "Достигнут предел версии связанной записи.");
        }

        var now = DateTime.UtcNow;
        // Find and revise purchases while their item links are still present.
        var changedPurchases = await purchases.ExecuteUpdateAsync(update => update.SetProperty(purchase => purchase.Revision, purchase => purchase.Revision + 1)
            .SetProperty(purchase => purchase.ModifiedOn, now), token);
        await _db.Items.Where(item => item.BudgetCategoryId == id)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.BudgetCategoryId, (Guid?)null)
            .SetProperty(item => item.CategoryState, ItemCategoryState.Archived)
            .SetProperty(item => item.ModifiedOn, now), token);
        var changedIncomes = await incomes.ExecuteUpdateAsync(update => update.SetProperty(income => income.CategoryId, (Guid?)null)
            .SetProperty(income => income.CategoryState, IncomeCategoryState.Archived)
            .SetProperty(income => income.CategoryRevision, income => income.CategoryRevision + 1)
            .SetProperty(income => income.ModifiedOn, now), token);
        await _db.ItemCategoryHistory.Where(entry => entry.BudgetCategoryId == id).ExecuteDeleteAsync(token);
        await _db.IncomeCategoryHistory.Where(entry => entry.CategoryId == id).ExecuteDeleteAsync(token);
        await category.ExecuteDeleteAsync(token);
        await transaction.CommitAsync(token);
        _events.QueueSynchronization(ServerSynchronization.Categories);
        if (changedPurchases > 0)
        {
            _events.QueueSynchronization(ServerSynchronization.PurchaseClassification);
        }

        if (changedIncomes > 0)
        {
            _events.QueueSynchronization(ServerSynchronization.IncomeClassification);
        }

        return NoContent();
    }
}
