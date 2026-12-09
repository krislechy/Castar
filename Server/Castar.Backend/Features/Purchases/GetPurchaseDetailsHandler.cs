using Castar.Api;
using Castar.Backend.Persistence;
using Microsoft.EntityFrameworkCore;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Purchases.PurchaseModel;

namespace Castar.Backend.Features.Purchases;

public sealed class GetPurchaseDetailsHandler
{
    private readonly PurchaseQueries purchases;
    private readonly CastarDbContext db;

    public GetPurchaseDetailsHandler(PurchaseQueries purchases, CastarDbContext db)
    {
        this.purchases = purchases;
        this.db = db;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid purchaseId,
        bool supportsItemCurrency,
        CancellationToken token)
    {
        var purchase = await purchases.FindWithItemsAsync(purchaseId, token);
        if (purchase is null)
        {
            return FeatureResults.NotFound();
        }

        if (!supportsItemCurrency && purchase.HasMultipleCurrencies())
        {
            return ItemCurrencyClientRequired();
        }

        var owner = await db.Users.AsNoTracking()
            .Where(user => user.Id == purchase.UserId)
            .Select(user => new PurchaseOwnerDto(user.Name, user.ImageRaw != null && user.ImageRaw.Length > 0))
            .SingleAsync(token);
        var categories = await ReadItemCategories(db, purchase.Items, token);
        return FeatureResults.Ok(PurchaseDtoFrom(purchase, owner, purchase.Items, deferItems: false, categories));
    }
}
