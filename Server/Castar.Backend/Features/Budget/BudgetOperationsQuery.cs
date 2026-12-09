using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Budget;

public sealed class BudgetOperationsQuery
{
    private readonly CastarDbContext _db;

    public BudgetOperationsQuery(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<BudgetOperationDto[]> ExecuteAsync(
        DateTime first,
        DateTime last,
        bool includeOpening,
        CancellationToken token)
    {
        await _db.Database.OpenConnectionAsync(token);
        await using var snapshot = ((SqliteConnection)_db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        await using var transaction = await _db.Database.UseTransactionAsync(snapshot, token);
        var incomes = await _db.Incomes.AsNoTracking()
            .Where(row => row.AddedOn >= first && row.AddedOn <= last)
            .Select(row => new { row.Currency, row.Sum, row.AddedOn, row.RateDate })
            .ToListAsync(token);
        var purchases = _db.Purchases.AsNoTracking().Where(row => row.AddedOn >= first && row.AddedOn <= last);
        var totals = await PurchaseBudgetLines.ReadTotalsAsync(_db, purchases, token);
        var operations = incomes.Select(row => new BudgetOperationDto(true, row.Currency, row.Sum, BudgetTime.AsUtc(row.AddedOn), row.RateDate ?? DateOnly.FromDateTime(BudgetTime.InZone(row.AddedOn, BudgetTime.Belgrade))))
            .Concat(totals.Select(row => row.AsOperation()));
        if (includeOpening)
        {
            operations = operations.Concat(await GetBudgetOpeningOperations(first, token));
        }

        return operations.ToArray();
    }

    private async Task<IEnumerable<BudgetOperationDto>> GetBudgetOpeningOperations(
        DateTime first,
        CancellationToken token)
    {
        // Keep equal native amounts together so historical FX still rounds each operation before counting it.
        var incomes = await _db.Incomes.AsNoTracking()
            .Where(row => row.AddedOn < first && row.RateDate != null)
            .GroupBy(row => new { row.Currency, row.RateDate, row.Sum })
            .Select(group => new BudgetOperationDto(true, group.Key.Currency, group.Key.Sum, null, group.Key.RateDate) { IsOpening = true, OpeningCount = group.LongCount() })
            .ToListAsync(token);
        var purchases = _db.Purchases.AsNoTracking().Where(row => row.AddedOn < first);
        var totals = await PurchaseBudgetLines.ReadTotalsAsync(_db, purchases, token);
        var openingPurchases = totals.Where(row => row.RateDate != null || row.ReceiptDate != null)
            .GroupBy(row => new { row.Currency, row.EffectiveRateDate, row.Amount })
            .Select(group => new BudgetOperationDto(false, group.Key.Currency, group.Key.Amount, null, group.Key.EffectiveRateDate) { IsOpening = true, OpeningCount = group.LongCount() });
        // Legacy rows need the Belgrade calendar day, including its historical UTC offset.
        var legacyIncomes = await _db.Incomes.AsNoTracking()
            .Where(row => row.AddedOn < first && row.RateDate == null)
            .Select(row => new { row.Currency, row.Sum, row.AddedOn })
            .ToListAsync(token);
        var legacy = legacyIncomes.Select(row => new BudgetOperationDto(true, row.Currency, row.Sum, null, BudgetTime.BelgradeDate(row.AddedOn)))
            .Concat(totals.Where(row => row.RateDate == null && row.ReceiptDate == null)
            .Select(row => new BudgetOperationDto(false, row.Currency, row.Amount, null, row.EffectiveRateDate)))
            .GroupBy(row => new { row.IsIncome, row.Currency, row.RateDate, row.Amount })
            .Select(group => group.First() with { IsOpening = true, OpeningCount = group.LongCount() });
        return incomes.Concat(openingPurchases).Concat(legacy);
    }
}
