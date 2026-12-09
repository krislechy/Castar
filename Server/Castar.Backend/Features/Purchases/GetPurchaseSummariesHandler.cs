using Castar.Api;
using Castar.Backend.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Castar.Backend.Features.Shared;
using Castar.Backend.Features.Budget;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Purchases.PurchaseModel;

namespace Castar.Backend.Features.Purchases;

public sealed class GetPurchaseSummariesHandler
{
    private readonly CastarDbContext db;

    public GetPurchaseSummariesHandler(CastarDbContext db)
    {
        this.db = db;
    }

    public async Task<FeatureResult> HandleAsync(
        DateTime start,
        DateTime finish,
        DateTimeOffset? startUtc,
        DateTimeOffset? finishUtc,
        bool supportsItemCurrency,
        CancellationToken token)
    {
        if (!TryReadRange(start, finish, startUtc, finishUtc, out var first, out var last))
        {
            return InvalidInput("Укажите допустимый период.");
        }

        await db.Database.OpenConnectionAsync(token);
        await using var snapshot = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        await using var transaction = await db.Database.UseTransactionAsync(snapshot, token);
        var purchaseQuery = db.Purchases.AsNoTracking().Where(row => row.AddedOn >= first && row.AddedOn <= last);
        var rows = await purchaseQuery.Select(row => new { Purchase = row, HasUncategorizedItems = row.Items.Any(item => item.BudgetCategoryId == null) })
            .ToListAsync(token);
        if (rows.Count == 0)
        {
            return FeatureResults.Ok(Array.Empty<PurchaseDto>());
        }

        var totals = await PurchaseBudgetLines.Build(db, purchaseQuery)
            .GroupBy(line => new { line.PurchaseId, line.Currency })
            .Select(group => new { group.Key.PurchaseId, group.Key.Currency, Amount = group.Sum(line => line.Amount) })
            .ToArrayAsync(token);
        var totalsByPurchase = totals.ToLookup(total => total.PurchaseId);
        if (!supportsItemCurrency && totalsByPurchase.Any(group => group.Count() > 1))
        {
            return ItemCurrencyClientRequired();
        }

        var ownerIds = rows.Select(row => row.Purchase.UserId).Distinct().ToArray();
        var owners = await db.Users.AsNoTracking()
            .Where(user => ownerIds.Contains(user.Id))
            .Select(user => new { user.Id, Owner = new PurchaseOwnerDto(user.Name, user.ImageRaw != null && user.ImageRaw.Length > 0) })
            .ToDictionaryAsync(user => user.Id, user => user.Owner, token);
        var editedIds = rows.Where(row => row.Purchase.Revision != 0 && row.Purchase.OriginalReceiptSnapshot != null)
            .Select(row => row.Purchase.Id)
            .ToArray();
        var changedLines = editedIds.Length == 0 ? [] : await db.Items.AsNoTracking()
            .Where(item => editedIds.Contains(item.PurchaseId))
            .ToListAsync(token);
        var lines = changedLines.ToLookup(item => item.PurchaseId);
        var result = rows.Select(row => PurchaseDtoFrom(row.Purchase, owners.GetValueOrDefault(row.Purchase.UserId), lines[row.Purchase.Id], deferItems: true, amounts: totalsByPurchase[row.Purchase.Id].Select(total => (total.Amount, total.Currency))
            .ToArray()) with
        {
            HasUncategorizedItems = row.HasUncategorizedItems
        })
            .ToArray();
        return FeatureResults.Ok(result);
    }
}
