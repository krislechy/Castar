using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.RecurringPurchases.RecurringPurchaseRules;

namespace Castar.Backend.Features.RecurringPurchases;

public sealed class ChangeRecurringPurchaseHandler
{
    private readonly CastarDbContext db;
    private readonly TimeProvider clock;
    private readonly IRecurringPurchaseChanges scheduler;

    public ChangeRecurringPurchaseHandler(
        CastarDbContext db,
        TimeProvider clock,
        IRecurringPurchaseChanges scheduler)
    {
        this.db = db;
        this.clock = clock;
        this.scheduler = scheduler;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid id,
        long revision,
        RecurringPurchaseAction action,
        CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var row = await db.RecurringPurchases.FindAsync([id], token);
        if (row is null)
        {
            return FeatureResults.NotFound();
        }

        if (row.Revision != revision || revision == long.MaxValue)
        {
            return RecurringPurchaseConflict();
        }

        if (action == RecurringPurchaseAction.Delete)
        {
            db.RecurringPurchases.Remove(row);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            scheduler.Changed();
            return FeatureResults.NoContent();
        }

        var schedule = RecurringPurchaseTemplate.Read(row);
        var anchor = schedule.Template.Purchase.AddedOn;
        if (!RecurringPurchaseTime.TryResolve(schedule, out var zone))
        {
            return InvalidInput("Измените часовой пояс регулярной покупки.");
        }

        switch (action)
        {
            case RecurringPurchaseAction.Pause:
                row.IsPaused = true;
                break;
            case RecurringPurchaseAction.Resume when row.IsPaused:
                row.NextOccurrence = RecurringPurchaseCalendar.FirstAfter(anchor, schedule.Frequency, zone, clock.GetUtcNow()
                    .UtcDateTime, row.NextOccurrence);
                row.NextRunUtc = RecurringPurchaseCalendar.GetUtc(anchor, schedule.Frequency, zone, row.NextOccurrence);
                ResetRetry(row);
                row.IsPaused = false;
                break;
            case RecurringPurchaseAction.Skip when row.NextRunUtc is not null:
                row.NextRunUtc = RecurringPurchaseCalendar.GetUtc(anchor, schedule.Frequency, zone, ++row.NextOccurrence);
                ResetRetry(row);
                break;
        }

        var categories = await RecurringPurchaseTemplate.GetCategoryIdsAsync(db, schedule.Template.Items, token);
        row.Revision++;
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        scheduler.Changed();
        return FeatureResults.Ok(RecurringPurchaseTemplate.ToDto(row, RecurringPurchaseTemplate.RemoveDeletedCategories(schedule, categories)));
    }
}
