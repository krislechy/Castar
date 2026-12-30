using System.Buffers.Binary;
using System.Security.Cryptography;
using Castar.Api;
using Castar.Backend.Features.Purchases;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.RecurringPurchases;

public sealed class RecurringPurchaseOccurrenceProcessor
{
    private readonly CastarDbContext _db;
    private readonly CreatePurchaseHandler _createPurchase;

    public RecurringPurchaseOccurrenceProcessor(CastarDbContext db, CreatePurchaseHandler createPurchase)
    {
        _db = db;
        _createPurchase = createPurchase;
    }

    public Task<ScheduledRun?> GetNextAsync(CancellationToken token)
    {
        return _db.RecurringPurchases.AsNoTracking()
            .Where(row => !row.IsPaused && row.NextRunUtc != null)
            .OrderBy(row => row.RetryAfterUtc ?? row.NextRunUtc)
            .ThenBy(row => row.NextRunUtc)
            .ThenBy(row => row.Id)
            .Select(row => new ScheduledRun(row.Id, row.NextRunUtc!.Value, row.RetryAfterUtc, row.RetryCount, row.Revision))
            .FirstOrDefaultAsync(token);
    }

    public async Task<DateTime?> DeferAsync(ScheduledRun run, DateTime nowUtc, CancellationToken token)
    {
        var count = Math.Min(run.RetryCount + 1, 9);
        var retryAfter = nowUtc.AddSeconds(Math.Min(3600, 15 * (1 << (count - 1))));
        var changed = await UnchangedOccurrence(run)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.RetryCount, count)
            .SetProperty(row => row.RetryAfterUtc, retryAfter), token);
        return changed == 0 ? null : retryAfter;
    }

    private IQueryable<RecurringPurchase> UnchangedOccurrence(ScheduledRun run) => _db.RecurringPurchases.Where(row => row.Id == run.Id && row.Revision == run.Revision && !row.IsPaused && row.NextRunUtc == run.Due && row.RetryCount == run.RetryCount && row.RetryAfterUtc == run.RetryAfter);
    public async Task<OccurrenceResult> ExecuteAsync(ScheduledRun run, CancellationToken token)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(token);
        var row = await UnchangedOccurrence(run).FirstOrDefaultAsync(token);
        if (row is null)
        {
            return new OccurrenceResult(false, null, false);
        }

        var due = run.Due;
        var schedule = RecurringPurchaseTemplate.Read(row);
        var header = schedule.Template.Purchase;
        var purchaseId = PurchaseId(row.Id, due);
        Purchase? purchase = null;
        if (!RecurringPurchaseTime.TryResolve(schedule, out var zone))
        {
            throw new TimeZoneNotFoundException();
        }

        if (!await _db.Users.AnyAsync(user => user.Id == row.UserId, token))
        {
            throw new InvalidOperationException("Владелец регулярной покупки недоступен.");
        }

        if (!await _db.Purchases.AnyAsync(purchase => purchase.Id == purchaseId, token))
        {
            var categories = await RecurringPurchaseTemplate.GetCategoryIdsAsync(_db, schedule.Template.Items, token);
            purchase = new Purchase
            {
                Id = purchaseId,
                UserId = row.UserId,
                Name = header.Name,
                IsTechnical = header.IsTechnical ?? false,
                Currency = header.Currency,
                AddedOn = due,
                RateDate = BudgetTime.BelgradeDate(due),
                RetailPlace = header.RetailPlace,
                RetailPlaceAddress = header.RetailPlaceAddress
            };
            foreach (var item in RecurringPurchaseTemplate.RemoveDeletedCategories(schedule, categories)
                .Template.Items)
            {
                purchase.Items.Add(new Item { Name = item.Name, Quantity = item.Quantity, Price = item.Price, Currency = item.Currency, BudgetCategoryId = item.Category?.Id, CategoryState = item.Category is null ? ItemCategoryState.Pending : ItemCategoryState.Confirmed });
            }

            await _createPurchase.AddAsync(purchase, token);
        }

        row.LastRunUtc = due;
        row.NextRunUtc = RecurringPurchaseCalendar.GetUtc(header.AddedOn, schedule.Frequency, zone, ++row.NextOccurrence);
        RecurringPurchaseRules.ResetRetry(row);
        row.Revision++;
        await _db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new OccurrenceResult(true, purchase, schedule.SendTelegramNotification != false);
    }

    private static Guid PurchaseId(Guid scheduleId, DateTime utc)
    {
        Span<byte> occurrence = stackalloc byte[24];
        scheduleId.TryWriteBytes(occurrence);
        BinaryPrimitives.WriteInt64LittleEndian(occurrence[16..], utc.Ticks);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(occurrence, hash);
        return new Guid(hash[..16]);
    }
}
