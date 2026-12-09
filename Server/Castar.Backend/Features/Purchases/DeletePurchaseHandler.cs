using Castar.Backend.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Purchases;

public sealed class DeletePurchaseHandler
{
    private readonly CastarDbContext _db;

    public DeletePurchaseHandler(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<PurchaseMutationResult> DeletePurchaseAsync(
        Guid purchaseId,
        long expectedRevision,
        CancellationToken cancellationToken = default,
        bool supportsItemCurrency = true)
    {
        var query = supportsItemCurrency ? _db.Purchases : _db.Purchases.WithItems();
        var purchase = await query.SingleOrDefaultAsync(x => x.Id == purchaseId, cancellationToken);
        if (purchase is null)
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

        // The database cascade removes the items in the same write as the purchase.
        _db.Purchases.Remove(purchase);
        await _db.SaveChangesAsync(cancellationToken);
        return PurchaseMutationResult.Applied;
    }
}
