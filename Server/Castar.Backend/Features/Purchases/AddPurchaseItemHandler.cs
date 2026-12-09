using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Castar.Models.SettingsModel;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;
using static Castar.Backend.Features.Purchases.PurchaseCategoryHistory;
using Castar.Api;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Purchases.PurchaseModel;
using static Castar.Backend.Features.Categories.CategorySelectionRules;

namespace Castar.Backend.Features.Purchases;

public sealed class AddPurchaseItemHandler
{
    private readonly CastarDbContext _db;
    private readonly SettingsModel settings;
    private readonly IBudgetEvents events;

    public AddPurchaseItemHandler(CastarDbContext db, SettingsModel settings, IBudgetEvents events)
    {
        _db = db;
        this.settings = settings;
        this.events = events;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid purchaseId,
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
        var result = await AddPurchaseItemAsync(purchaseId, revision, input.Name, input.Quantity, input.Price, token, input.Category?.Id, input.Category is not null, input.Currency, policy, supportsItemCurrency);
        if (result == PurchaseMutationResult.InvalidCurrency)
        {
            return InvalidManualCurrency(policy);
        }

        return CompleteManualCategoryWrite(result, input.Category, _db, purchaseId, events);
    }

    public async Task<PurchaseMutationResult> AddPurchaseItemAsync(
        Guid purchaseId,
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
        if (purchase is null)
        {
            return PurchaseMutationResult.NotFound;
        }

        if (purchase.Revision != expectedRevision)
        {
            return PurchaseMutationResult.Conflict;
        }

        if (IsFiscal(_db, purchase))
        {
            return PurchaseMutationResult.FiscalItemAddition;
        }

        var validation = ResolveItemCurrency(purchase, null, currency, currencyPolicy, supportsItemCurrency, fiscal: false, out var storedCurrency);
        if (validation != PurchaseMutationResult.Applied)
        {
            return validation;
        }

        storedCurrency ??= ManualCurrencySettings.NormalizeCode(purchase.Currency);
        if (storedCurrency is null && supportsItemCurrency)
        {
            storedCurrency = (currencyPolicy ?? ManualCurrencySettings.Default).DefaultCurrency;
        }

        var (unitPrice, sum) = purchase.CalculateManualItemAmounts(quantity, price, storedCurrency);
        var lineNumber = purchase.Items.Select(item => _db.Entry(item)
            .Property<int?>(CastarDbContext.LineNumber)
            .CurrentValue ?? -1)
            .DefaultIfEmpty(-1)
            .Max() + 1;
        var item = new Item
        {
            PurchaseId = purchase.Id,
            Name = name,
            Quantity = quantity,
            Price = unitPrice,
            Sum = sum,
            Currency = storedCurrency
        };
        purchase.Items.Add(item);
        _db.Entry(item).State = EntityState.Added;
        _db.Entry(item).Property<int?>(CastarDbContext.LineNumber).CurrentValue = lineNumber;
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
