using Castar.Api;
using Castar.Backend.Features.Shared;

namespace Castar.Backend.Features.Purchases;

public sealed class GetPurchaseReceiptSourceHandler
{
    private readonly PurchaseQueries purchases;

    public GetPurchaseReceiptSourceHandler(PurchaseQueries purchases)
    {
        this.purchases = purchases;
    }

    public async Task<FeatureResult> HandleAsync(Guid purchaseId, CancellationToken token)
    {
        var (found, source, isLegacy) = await purchases.GetReceiptSourceAsync(purchaseId, token);
        return found ? FeatureResults.Ok(new PurchaseReceiptSourceDto(source, isLegacy)) : FeatureResults.NotFound();
    }
}
