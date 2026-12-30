using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Castar.Models.SettingsModel;
using Microsoft.Data.Sqlite;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;
using static Castar.Backend.Features.Purchases.PurchaseCategoryHistory;
using static Castar.Backend.Features.Shared.CategoryKeys;
using Castar.Api;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Purchases.PurchaseModel;

namespace Castar.Backend.Features.Purchases;

public sealed class EditPurchaseHeaderHandler
{
    private readonly CastarDbContext _db;
    private readonly SettingsModel settings;

    public EditPurchaseHeaderHandler(CastarDbContext db, SettingsModel settings)
    {
        _db = db;
        this.settings = settings;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid purchaseId,
        long revision,
        PurchaseWriteDto input,
        bool supportsItemCurrency,
        CancellationToken token)
    {
        if (revision < 0)
        {
            return InvalidInput("Укажите версию покупки.");
        }

        if (ValidatePurchase(input) is { } invalid)
        {
            return invalid;
        }

        if (!TryReadTime(input.AddedOn, input.AddedOnUtc, out var date))
        {
            return InvalidInput("Укажите дату покупки.");
        }

        var policy = settings.ManualCurrencies;
        var result = await EditPurchaseAsync(purchaseId, revision, input.Name, input.RetailPlace, input.RetailPlaceAddress, date, input.Currency, policy, token, input.UserId, legacyDate: input.AddedOnUtc is null ? input.AddedOn : null, supportsItemCurrency: supportsItemCurrency, isTechnical: input.IsTechnical);
        if (result == PurchaseMutationResult.InvalidOwner)
        {
            return InvalidInput("Выберите существующего пользователя.");
        }

        return result == PurchaseMutationResult.InvalidCurrency ? InvalidManualCurrency(policy) : PurchaseMutation(result);
    }

    public async Task<PurchaseMutationResult> EditPurchaseAsync(
        Guid purchaseId,
        long expectedRevision,
        string name,
        string? retailPlace,
        string? retailPlaceAddress,
        DateTime addedOn,
        string? currency = null,
        ManualCurrencySettings? currencyPolicy = null,
        CancellationToken cancellationToken = default,
        Guid? userId = null,
        DateTime? legacyDate = null,
        bool supportsItemCurrency = true,
        bool? isTechnical = null)
    {
        var purchase = await _db.Purchases.WithItems().SingleOrDefaultAsync(x => x.Id == purchaseId, cancellationToken);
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

        if (legacyDate is { } local && purchase.AddedOn is { } current && BudgetTime.InZone(current, BudgetTime.Belgrade) == local)
        {
            addedOn = current;
        }

        var ownerId = userId ?? purchase.UserId;
        var changingOwner = ownerId != purchase.UserId;
        if (changingOwner && !await _db.Users.AnyAsync(owner => owner.Id == ownerId, cancellationToken))
        {
            return PurchaseMutationResult.InvalidOwner;
        }

        if (currency is not null)
        {
            var suppliedCurrency = ManualCurrencySettings.NormalizeCode(currency);
            if (suppliedCurrency is null)
            {
                return PurchaseMutationResult.InvalidCurrency;
            }

            if (suppliedCurrency != purchase.Currency)
            {
                return IsFiscal(_db, purchase) ? PurchaseMutationResult.FiscalCurrency : PurchaseMutationResult.ItemCurrencyInUse;
            }
        }

        var headerChanged = purchase.Name != name || purchase.RetailPlace != retailPlace || purchase.RetailPlaceAddress != retailPlaceAddress || purchase.AddedOn != addedOn || changingOwner;
        if (!headerChanged && (isTechnical is null || isTechnical == purchase.IsTechnical))
        {
            return PurchaseMutationResult.Applied;
        }

        if (headerChanged && IsFiscal(_db, purchase))
        {
            PreserveOriginalReceipt(purchase);
        }

        purchase.IsTechnical = isTechnical ?? purchase.IsTechnical;
        purchase.Name = name;
        if (NormalizeCategoryKeyPart(purchase.RetailPlace) != NormalizeCategoryKeyPart(retailPlace))
        {
            foreach (var item in purchase.Items)
            {
                ResetAutomaticCategory(item);
            }
        }

        purchase.RetailPlace = retailPlace;
        purchase.RetailPlaceAddress = retailPlaceAddress;
        purchase.AddedOn = addedOn;
        purchase.UserId = ownerId;
        purchase.Revision = checked(purchase.Revision + 1);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (changingOwner && error.InnerException is SqliteException { SqliteExtendedErrorCode: 787 })
        {
            return PurchaseMutationResult.InvalidOwner;
        }

        return PurchaseMutationResult.Applied;
    }
}
