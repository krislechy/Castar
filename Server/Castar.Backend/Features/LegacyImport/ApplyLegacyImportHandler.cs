using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.LegacyImport.LegacyImportData;

namespace Castar.Backend.Features.LegacyImport;

public sealed class ApplyLegacyImportHandler
{
    private readonly CastarDbContext _db;

    public ApplyLegacyImportHandler(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<ImportResult> HandleAsync(
        LegacyImportData data,
        string? target,
        CurrencyRateDto[] quotes,
        DateTime? replaceBefore,
        CancellationToken token)
    {
        data.ValidateReplacement(replaceBefore);
        await using var transaction = await _db.Database.BeginTransactionAsync(token);
        var knownOwners = await _db.Users.AsNoTracking().ToListAsync(token);
        var owners = new Dictionary<Guid, Guid>();
        var createdOwners = 0;
        foreach (var source in data.OwnerIds)
        {
            var matches = knownOwners.Where(user => user.TelegramId == source.Value).ToArray();
            if (matches.Length > 1)
            {
                throw new InvalidDataException("More than one user has the Telegram ID of an archived owner.");
            }

            if (matches.Length == 1)
            {
                owners[source.Key] = matches[0].Id;
                continue;
            }

            if (knownOwners.Any(user => user.Id == source.Key))
            {
                throw new InvalidDataException("An archived owner ID conflicts with an existing user.");
            }

            _db.Users.Add(new User { Id = source.Key, TelegramId = source.Value, Name = "Пользователь из архива", ColorRaw = [255, 85, 94, 108], TelegramNotificationsEnabled = false });
            owners[source.Key] = source.Key;
            createdOwners++;
        }

        var removed = replaceBefore is { } cutoff ? await RemoveReplacedRowsAsync(data, _db, cutoff, owners, token) : default;
        var incomeCount = 0;
        foreach (var batch in data.Incomes.Chunk(200))
        {
            var ids = batch.Select(row => row.Id).ToArray();
            var current = await _db.Incomes.AsNoTracking()
                .Where(row => ids.Contains(row.Id))
                .ToDictionaryAsync(row => row.Id, token);
            foreach (var source in batch)
            {
                var ownerId = owners[source.UserId];
                if (current.TryGetValue(source.Id, out var entry))
                {
                    if (!SameIncome(source, entry, ownerId))
                    {
                        throw new InvalidDataException($"Archive income {source.Id} conflicts with an existing record.");
                    }

                    continue;
                }

                var created = source.Clone<Income>();
                created.UserId = ownerId;
                _db.Incomes.Add(created);
                incomeCount++;
            }
        }

        var purchaseCount = 0;
        var itemCount = 0;
        foreach (var batch in data.Purchases.Chunk(200))
        {
            var ids = batch.Select(row => row.Id).ToArray();
            var current = await _db.Purchases.AsNoTracking()
                .Include(row => row.Items)
                .Include(row => row.Adjustment)
                .Where(row => ids.Contains(row.Id))
                .ToDictionaryAsync(row => row.Id, token);
            foreach (var source in batch)
            {
                var ownerId = owners[source.UserId];
                if (current.TryGetValue(source.Id, out var entry))
                {
                    if (!SamePurchase(source, entry, ownerId))
                    {
                        throw new InvalidDataException($"Archive purchase {source.Id} conflicts with an existing record.");
                    }

                    continue;
                }

                var created = source.Clone<Purchase>();
                created.UserId = ownerId;
                created.Items = new(source.Items.Select(item => item.Clone<Item>()));
                created.PreserveImportedTotal();
                _db.Purchases.Add(created);
                var line = 0;
                foreach (var item in created.Items)
                {
                    _db.Entry(item).Property<int?>("LineNumber").CurrentValue = line++;
                }

                purchaseCount++;
                itemCount += created.Items.Count;
            }
        }

        var rateCount = await WriteMissingQuotesAsync(_db, target, quotes, token);
        if (_db.ChangeTracker.HasChanges())
        {
            await _db.SaveChangesAsync(token);
        }

        await transaction.CommitAsync(token);
        return new(createdOwners, incomeCount, purchaseCount, itemCount, rateCount, removed.Incomes, removed.Purchases, removed.Items);
    }

    private async Task<(int Incomes, int Purchases, int Items)> RemoveReplacedRowsAsync(
        LegacyImportData data,
        CastarDbContext _db,
        DateTime cutoff,
        Dictionary<Guid, Guid> owners,
        CancellationToken token)
    {
        var oldIncomes = _db.Incomes.Where(row => row.AddedOn < cutoff);
        var oldPurchases = _db.Purchases.Where(row => row.AddedOn < cutoff);
        if (await oldIncomes.CountAsync(token) == data.Incomes.Length && await oldPurchases.CountAsync(token) == data.Purchases.Length)
        {
            var currentIncomes = await oldIncomes.AsNoTracking().ToDictionaryAsync(row => row.Id, token);
            var currentPurchases = await oldPurchases.AsNoTracking()
                .Include(row => row.Items)
                .Include(row => row.Adjustment)
                .ToDictionaryAsync(row => row.Id, token);
            if (data.Incomes.All(source => currentIncomes.TryGetValue(source.Id, out var entry) && entry.MessageId == 0 && SameIncome(source, entry, owners[source.UserId])) && data.Purchases.All(source => currentPurchases.TryGetValue(source.Id, out var entry) && entry.MessageId == 0 && entry.TelegramOriginUserId is null && entry.Revision == 0 && entry.OriginalReceiptSnapshot is null && SamePurchase(source, entry, owners[source.UserId])))
            {
                return default;
            }
        }

        var items = await _db.Items.CountAsync(item => oldPurchases.Any(purchase => purchase.Id == item.PurchaseId), token);
        var purchasesRemoved = await oldPurchases.ExecuteDeleteAsync(token);
        var incomesRemoved = await oldIncomes.ExecuteDeleteAsync(token);
        return (incomesRemoved, purchasesRemoved, items);
    }

    private static bool SameIncome(
        Income source,
        Income entry,
        Guid ownerId) => entry.UserId == ownerId && entry.Sum == source.Sum && entry.Source == source.Source && entry.AddedOn == source.AddedOn && entry.Currency == source.Currency && entry.RateDate == source.RateDate;
    private static bool SamePurchase(
        Purchase source,
        Purchase entry,
        Guid ownerId) => entry.UserId == ownerId && entry.Name == source.Name && entry.TotalSum == source.TotalSum && entry.Currency == source.Currency && entry.AddedOn == source.AddedOn && entry.RateDate == source.RateDate && entry.ReceiptDate is null && entry.RawData is null && entry.ReceiptSource is null && entry.RetailPlace is null && entry.RetailPlaceAddress is null && entry.Items.OrderBy(item => item.Id).Select(ItemKey).SequenceEqual(source.Items.OrderBy(item => item.Id).Select(ItemKey));
    private static (Guid Id, string Name, double Quantity, decimal Price, decimal Amount, string? Currency) ItemKey(Item item) => (item.Id, item.Name, item.Quantity, item.Price, item.Sum, item.Currency);
    private static async Task<int> WriteMissingQuotesAsync(
        CastarDbContext _db,
        string? target,
        CurrencyRateDto[] quotes,
        CancellationToken token)
    {
        if (target is null or LegacyImportData.Currency || quotes.Length == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var count = 0;
        foreach (var batch in quotes.Chunk(200))
        {
            var dates = batch.Select(quote => quote.Date).ToArray();
            var stored = await _db.ExchangeRates.Where(row => row.Target == target && row.Source == LegacyImportData.Currency && dates.Contains(row.Date))
                .ToDictionaryAsync(row => row.Date, token);
            foreach (var quote in batch)
            {
                if (stored.TryGetValue(quote.Date, out var existing))
                {
                    if (existing.Rate > 0 && existing.QuotedOn >= quote.QuotedOn && existing.QuotedOn <= quote.Date)
                    {
                        continue;
                    }

                    existing.QuotedOn = quote.QuotedOn;
                    existing.Rate = quote.Rate;
                    existing.RetrievedUtc = now;
                }
                else
                {
                    _db.ExchangeRates.Add(new ExchangeRateEntry { Source = LegacyImportData.Currency, Target = target, Date = quote.Date, QuotedOn = quote.QuotedOn, Rate = quote.Rate, RetrievedUtc = now });
                }

                count++;
            }
        }

        return count;
    }
}
