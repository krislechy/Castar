using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Purchases;

public sealed class MergePurchasesHandler
{
    private readonly CastarDbContext _db;

    public MergePurchasesHandler(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<FeatureResult> HandleAsync(Guid targetId, PurchaseRevisionDto?[] selection, CancellationToken token)
    {
        var revisions = new Dictionary<Guid, long>(selection.Length);
        foreach (var entry in selection)
        {
            if (entry is null || entry.Id == Guid.Empty || entry.Revision < 0 || !revisions.TryAdd(entry.Id, entry.Revision))
            {
                return FeatureResults.Invalid("Передайте разные покупки и их актуальные версии.");
            }
        }

        if (revisions.Count < 2 || !revisions.ContainsKey(targetId))
        {
            return FeatureResults.Invalid("Выберите минимум две покупки, включая ту, в которую будут перенесены товары.");
        }

        var ids = revisions.Keys.ToArray();
        var purchases = await _db.Purchases.WithItems()
            .Where(purchase => ids.Contains(purchase.Id))
            .ToDictionaryAsync(purchase => purchase.Id, token);
        if (purchases.Count != ids.Length || purchases.Values.Any(purchase => purchase.Revision != revisions[purchase.Id]))
        {
            return FeatureResults.Conflict("Покупки изменились", "Список покупок обновится. Выберите покупки заново.");
        }

        if (purchases.Values.Any(purchase => !PurchaseAggregate.CanMerge(purchase) || PurchaseAggregate.IsFiscal(_db, purchase)))
        {
            return FeatureResults.Invalid("Объединять можно только покупки, добавленные вручную.");
        }

        var target = purchases[targetId];
        var rateDate = GetRateDate(target);
        if (purchases.Values.Any(purchase => GetRateDate(purchase) != rateDate))
        {
            return FeatureResults.Invalid("Выберите покупки за одну дату курса, чтобы сохранить исторические курсы товаров.");
        }

        var sources = ids.Where(id => id != targetId).Select(id => purchases[id]).ToArray();
        var items = target.Items.Concat(sources.SelectMany(purchase => purchase.Items)).ToArray();
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            item.Purchase = target;
            item.PurchaseId = targetId;
            _db.Entry(item).Property<int?>(CastarDbContext.LineNumber).CurrentValue = index;
        }

        target.Revision = checked(target.Revision + 1);
        _db.ChangeTracker.DetectChanges();
        _db.Purchases.RemoveRange(sources);
        await _db.SaveChangesAsync(token);
        return FeatureResults.NoContent();
    }

    private static DateOnly? GetRateDate(Purchase purchase) =>
        purchase.RateDate ?? (purchase.AddedOn is { } date ? BudgetTime.BelgradeDate(date) : null);
}
