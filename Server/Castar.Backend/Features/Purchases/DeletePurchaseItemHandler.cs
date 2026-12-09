using Castar.Backend.Persistence;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;

namespace Castar.Backend.Features.Purchases;

public sealed class DeletePurchaseItemHandler
{
    private readonly CastarDbContext _db;

    public DeletePurchaseItemHandler(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<PurchaseMutationResult> DeletePurchaseItemAsync(
        Guid purchaseId,
        Guid itemId,
        long expectedRevision,
        CancellationToken cancellationToken = default,
        bool supportsItemCurrency = true)
    {
        var purchase = await _db.Purchases.WithItems().SingleOrDefaultAsync(x => x.Id == purchaseId, cancellationToken);
        if (purchase?.Items.FirstOrDefault(item => item.Id == itemId) is not { } item)
        {
            return PurchaseMutationResult.NotFound;
        }

        if (purchase.Revision != expectedRevision)
        {
            return PurchaseMutationResult.Conflict;
        }

        if (!supportsItemCurrency && purchase.HasMultipleCurrencies())
        {
            return PurchaseMutationResult.UnsupportedItemCurrency;
        }

        if (IsFiscal(_db, purchase))
        {
            return PurchaseMutationResult.FiscalItemDeletion;
        }

        purchase.Items.Remove(item);
        _db.Items.Remove(item);
        purchase.Revision = checked(purchase.Revision + 1);
        await _db.SaveChangesAsync(cancellationToken);
        return PurchaseMutationResult.Applied;
    }
}
