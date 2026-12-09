using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;
using static Castar.Backend.Features.Purchases.PurchaseCategoryHistory;
using static Castar.Backend.Features.Shared.CategoryKeys;

namespace Castar.Backend.Features.Purchases;

public sealed class UpdatePurchaseHandler
{
    private readonly CastarDbContext _db;

    public UpdatePurchaseHandler(CastarDbContext db)
    {
        _db = db;
    }

    public async Task UpdateAsync(Purchase purchase, CancellationToken cancellationToken = default)
    {
        var current = await _db.Purchases.WithItems()
            .SingleOrDefaultAsync(x => x.Id == purchase.Id, cancellationToken) ?? throw new InvalidOperationException("Покупка больше не существует.");
        ThrowIfFiscal(_db, current);
        if (current.Revision != purchase.Revision)
        {
            throw new DbUpdateConcurrencyException("Покупка уже изменилась.");
        }

        current.Name = purchase.Name;
        var merchantChanged = NormalizeCategoryKeyPart(current.RetailPlace) != NormalizeCategoryKeyPart(purchase.RetailPlace);
        current.RetailPlace = purchase.RetailPlace;
        current.RetailPlaceAddress = purchase.RetailPlaceAddress;
        current.AddedOn = purchase.AddedOn;
        var existing = current.Items.ToDictionary(x => x.Id);
        for (var index = 0; index < purchase.Items.Count; index++)
        {
            var item = purchase.Items[index];
            if (item.Id == Guid.Empty)
            {
                item.PurchaseId = purchase.Id;
                item.Purchase = current;
                _db.Items.Add(item);
                _db.Entry(item).Property<int?>(CastarDbContext.LineNumber).CurrentValue = index;
            }
            else if (existing.Remove(item.Id, out var currentItem))
            {
                if (merchantChanged || NormalizeCategoryKeyPart(currentItem.Name) != NormalizeCategoryKeyPart(item.Name))
                {
                    ResetAutomaticCategory(currentItem);
                }

                currentItem.Name = item.Name;
                currentItem.Price = item.Price;
                currentItem.Quantity = item.Quantity;
                currentItem.Currency = item.Currency;
                _db.Entry(currentItem).Property<int?>(CastarDbContext.LineNumber).CurrentValue = index;
            }
            else
            {
                throw new InvalidOperationException("Товар больше не принадлежит этой покупке.");
            }
        }

        foreach (var removed in existing.Values)
        {
            current.Items.Remove(removed);
            _db.Items.Remove(removed);
        }

        current.RecalculateManualTotals();
        current.Revision = checked(current.Revision + 1);
        await _db.SaveChangesAsync(cancellationToken);
        purchase.Revision = current.Revision;
    }
}
