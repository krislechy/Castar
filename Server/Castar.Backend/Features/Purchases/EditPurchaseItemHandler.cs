using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Castar.Models.SettingsModel;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;
using static Castar.Backend.Features.Purchases.PurchaseCategoryHistory;
using static Castar.Backend.Features.Shared.CategoryKeys;
using Castar.Api;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Purchases.PurchaseModel;
using static Castar.Backend.Features.Categories.CategorySelectionRules;

namespace Castar.Backend.Features.Purchases;

public sealed class EditPurchaseItemHandler
{
    private readonly CastarDbContext _db;
    private readonly SettingsModel settings;
    private readonly IBudgetEvents events;

    public EditPurchaseItemHandler(CastarDbContext db, SettingsModel settings, IBudgetEvents events)
    {
        _db = db;
        this.settings = settings;
        this.events = events;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid purchaseId,
        Guid itemId,
        long revision,
        PurchaseItemWriteDto input,
        bool supportsItemCurrency,
        CancellationToken token)
    {
        if (revision < 0)
        {
            return InvalidInput("Укажите версию покупки.");
        }

        if (ValidatePurchaseItem(input) is { } invalid)
        {
            return invalid;
        }

        if (!await IsValidCategoryAsync(input.Category, BudgetEvents.Purchase, _db, token))
        {
            return InvalidInput("Выберите существующую категорию расходов.");
        }

        var policy = settings.ManualCurrencies;
        var result = await EditPurchaseItemAsync(purchaseId, itemId, revision, input.Name, input.Quantity, input.Price, token, input.Category?.Id, input.Category is not null, input.Currency, policy, supportsItemCurrency);
        if (result == PurchaseMutationResult.InvalidCurrency)
        {
            return InvalidManualCurrency(policy);
        }

        return CompleteManualCategoryWrite(result, input.Category, _db, purchaseId, events);
    }

    public async Task<PurchaseMutationResult> EditPurchaseItemAsync(
        Guid purchaseId,
        Guid itemId,
        long expectedRevision,
        string name,
        double quantity,
        decimal price,
        CancellationToken cancellationToken = default,
        Guid? categoryId = null,
        bool updateCategory = false,
        string? currency = null,
        ManualCurrencySettings? currencyPolicy = null,
        bool supportsItemCurrency = true)
    {
        await using var historyTransaction = updateCategory ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        var purchase = await _db.Purchases.WithItems().SingleOrDefaultAsync(x => x.Id == purchaseId, cancellationToken);
        if (purchase?.Items.FirstOrDefault(item => item.Id == itemId) is not { } item)
        {
            return PurchaseMutationResult.NotFound;
        }

        if (purchase.Revision != expectedRevision)
        {
            return PurchaseMutationResult.Conflict;
        }

        var fiscal = IsFiscal(_db, purchase);
        if (fiscal && (item.Quantity != quantity || item.Price != price))
        {
            return PurchaseMutationResult.FiscalItemAmounts;
        }

        var validation = ResolveItemCurrency(purchase, item, currency, currencyPolicy, supportsItemCurrency, fiscal, out var storedCurrency);
        if (validation != PurchaseMutationResult.Applied)
        {
            return validation;
        }

        var (unitPrice, sum) = item.Quantity != quantity || item.Price != price ? purchase.CalculateManualItemAmounts(quantity, price, storedCurrency) : (item.Price, item.Sum);
        var amountChanged = item.Quantity != quantity || item.Price != unitPrice;
        var currencyChanged = storedCurrency != item.Currency;
        var lineChanged = item.Name != name || amountChanged || currencyChanged;
        if (!lineChanged && (!updateCategory || categoryId.HasValue && item.CategoryState == ItemCategoryState.Confirmed && item.BudgetCategoryId == categoryId))
        {
            return PurchaseMutationResult.Unchanged;
        }

        if (lineChanged && fiscal)
        {
            PreserveOriginalReceipt(purchase);
        }

        if (!updateCategory && NormalizeCategoryKeyPart(item.Name) != NormalizeCategoryKeyPart(name))
        {
            ResetAutomaticCategory(item);
        }

        item.Name = name;
        if (amountChanged || currencyChanged)
        {
            item.Quantity = quantity;
            item.Price = unitPrice;
            item.Sum = sum;
            item.Currency = storedCurrency;
        }

        if (updateCategory)
        {
            await ConfirmCategoryAsync(_db, purchase, item, categoryId, cancellationToken);
        }

        purchase.Revision = checked(purchase.Revision + 1);
        await _db.SaveChangesAsync(cancellationToken);
        if (historyTransaction is not null)
        {
            await historyTransaction.CommitAsync(cancellationToken);
        }

        return PurchaseMutationResult.Applied;
    }
}
