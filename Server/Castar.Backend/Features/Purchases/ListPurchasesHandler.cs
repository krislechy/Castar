using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Purchases.PurchaseModel;

namespace Castar.Backend.Features.Purchases;

public sealed class ListPurchasesHandler
{
    private readonly PurchaseQueries purchases;
    private readonly CastarDbContext db;

    public ListPurchasesHandler(PurchaseQueries purchases, CastarDbContext db)
    {
        this.purchases = purchases;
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

        var entries = await purchases.ListAsync(first, last, token);
        if (!supportsItemCurrency && entries.Any(purchase => purchase.HasMultipleCurrencies()))
        {
            return ItemCurrencyClientRequired();
        }

        var categories = await ReadItemCategories(db, entries.SelectMany(entry => entry.Items), token);
        return FeatureResults.Ok(entries.Select(purchase => PurchaseDtoFrom(purchase, new PurchaseOwnerDto(purchase.User.Name, purchase.User.ImageRaw is { Length: > 0 }), purchase.Items, deferItems: false, categories))
            .ToArray());
    }
}
