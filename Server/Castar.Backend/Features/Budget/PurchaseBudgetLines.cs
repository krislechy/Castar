using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Budget;
// Shared by budget operations, category statistics and purchase summaries.
internal static class PurchaseBudgetLines
{
    internal static IQueryable<PurchaseBudgetLine> Build(CastarDbContext db, IQueryable<Purchase> purchases)
    {
        var items =
            from item in db.Items.AsNoTracking()
            join purchase in purchases on item.PurchaseId equals purchase.Id
            select new PurchaseBudgetLine
            {
                PurchaseId = purchase.Id,
                CategoryId = item.BudgetCategoryId,
                Currency = item.Currency,
                Amount = item.Sum,
                AddedOn = purchase.AddedOn,
                RateDate = purchase.RateDate,
                ReceiptDate = purchase.ReceiptDate
            };
        var adjustments =
            from adjustment in db.PurchaseAdjustments.AsNoTracking()
            join purchase in purchases on adjustment.PurchaseId equals purchase.Id
            // A zero adjustment with items can carry receipt metadata; it contributes no expense.
            where adjustment.Amount != 0 || !purchase.Items.Any()
            select new PurchaseBudgetLine
            {
                PurchaseId = purchase.Id,
                CategoryId = null,
                Currency = adjustment.Currency,
                Amount = adjustment.Amount,
                AddedOn = purchase.AddedOn,
                RateDate = purchase.RateDate,
                ReceiptDate = purchase.ReceiptDate
            };
        return items.Concat(adjustments);
    }

    internal static Task<List<PurchaseBudgetAmount>> ReadTotalsAsync(
        CastarDbContext db,
        IQueryable<Purchase> purchases,
        CancellationToken token)
    {
        return Build(db, purchases)
            .GroupBy(line => new { line.PurchaseId, line.Currency, line.AddedOn, line.RateDate, line.ReceiptDate })
            .Select(group => new PurchaseBudgetAmount(group.Key.Currency, group.Sum(line => line.Amount), group.Key.AddedOn, group.Key.RateDate, group.Key.ReceiptDate))
            .ToListAsync(token);
    }

    internal sealed class PurchaseBudgetLine
    {
        public Guid PurchaseId
        {
            get; init;
        }
        public Guid? CategoryId
        {
            get; init;
        }
        public string? Currency
        {
            get; init;
        }
        public decimal Amount
        {
            get; init;
        }
        public DateTime? AddedOn
        {
            get; init;
        }
        public DateOnly? RateDate
        {
            get; init;
        }
        public DateOnly? ReceiptDate
        {
            get; init;
        }
    }

    internal sealed record PurchaseBudgetAmount(string? Currency, decimal Amount, DateTime? AddedOn, DateOnly? RateDate, DateOnly? ReceiptDate)
    {
        internal DateOnly? EffectiveRateDate => RateDate ?? ReceiptDate ?? (AddedOn is { } date ? BudgetTime.BelgradeDate(date) : null);

        internal BudgetOperationDto AsOperation() => new(false, Currency, Amount, AddedOn is { } date ? BudgetTime.AsUtc(date) : null, EffectiveRateDate, ReceiptDate);
    }
}
