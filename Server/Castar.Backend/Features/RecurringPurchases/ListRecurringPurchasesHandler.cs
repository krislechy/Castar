using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Purchases.PurchaseModel;
using static Castar.Backend.Features.RecurringPurchases.RecurringPurchaseRules;

namespace Castar.Backend.Features.RecurringPurchases;

public sealed class ListRecurringPurchasesHandler
{
    private readonly CastarDbContext db;

    public ListRecurringPurchasesHandler(CastarDbContext db)
    {
        this.db = db;
    }

    public async Task<FeatureResult> HandleAsync(bool supportsItemCurrency, CancellationToken token)
    {
        var rows = await db.RecurringPurchases.AsNoTracking()
            .OrderBy(row => row.IsPaused)
            .ThenBy(row => row.NextRunUtc)
            .ThenBy(row => row.Id)
            .ToArrayAsync(token);
        var schedules = rows.Select(row => (Row: row, Schedule: RecurringPurchaseTemplate.Read(row))).ToArray();
        if (!supportsItemCurrency && schedules.Any(entry => ContainsForeignItemCurrency(entry.Schedule.Template)))
        {
            return ItemCurrencyClientRequired();
        }

        var categories = await RecurringPurchaseTemplate.GetCategoryIdsAsync(db, schedules.SelectMany(entry => entry.Schedule.Template.Items), token);
        return FeatureResults.Ok(schedules.Select(entry => RecurringPurchaseTemplate.ToDto(entry.Row, RecurringPurchaseTemplate.RemoveDeletedCategories(entry.Schedule, categories)))
            .ToArray());
    }
}
