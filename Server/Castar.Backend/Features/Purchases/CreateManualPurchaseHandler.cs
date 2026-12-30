using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Users;
using Castar.Models.DataBase;
using Castar.Models.SettingsModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Purchases.PurchaseModel;

namespace Castar.Backend.Features.Purchases;

public sealed class CreateManualPurchaseHandler
{
    private readonly PurchaseQueries purchases;
    private readonly CreatePurchaseHandler _createPurchase;
    private readonly UserQueries users;
    private readonly SettingsModel settings;
    private readonly CastarDbContext db;
    private readonly IBudgetEvents events;

    public CreateManualPurchaseHandler(
        PurchaseQueries purchases,
        CreatePurchaseHandler createPurchase,
        UserQueries users,
        SettingsModel settings,
        CastarDbContext db,
        IBudgetEvents events)
    {
        this.purchases = purchases;
        _createPurchase = createPurchase;
        this.users = users;
        this.settings = settings;
        this.db = db;
        this.events = events;
    }

    public async Task<FeatureResult> HandleAsync(
        PurchaseCreateDto input,
        bool supportsItemCurrency,
        CancellationToken token)
    {
        if (input.Id == Guid.Empty || input.Purchase is null || input.Items is not { Length: > 0 and <= 250 })
        {
            return InvalidInput("Добавьте от 1 до 250 товаров.");
        }

        var hasItemCurrencies = input.Items.Any(item => item?.Currency is not null);
        if (!supportsItemCurrency && hasItemCurrencies)
        {
            return ItemCurrencyClientRequired();
        }

        var header = input.Purchase;
        if (ValidatePurchase(header) is { } invalid)
        {
            return invalid;
        }

        if (!TryReadTime(header.AddedOn, header.AddedOnUtc, out var date))
        {
            return InvalidInput("Укажите дату покупки.");
        }

        var policy = settings.ManualCurrencies;
        var itemsOnly = header.Currency is null && hasItemCurrencies;
        string? currency = null;
        if (!itemsOnly)
        {
            currency = header.Currency is null ? policy.DefaultCurrency : ManualCurrencySettings.NormalizeCode(header.Currency);
        }

        if (!itemsOnly && !policy.Allows(currency))
        {
            return InvalidManualCurrency(policy);
        }

        if (header.UserId is not { } ownerId || await users.FindAsync(ownerId, token) is null)
        {
            return InvalidInput("Выберите существующего пользователя.");
        }

        var purchase = new Purchase
        {
            Id = input.Id,
            IsManual = true,
            UserId = ownerId,
            AddedOn = date,
            Currency = currency,
            Name = header.Name,
            IsTechnical = header.IsTechnical ?? false,
            RetailPlace = header.RetailPlace,
            RetailPlaceAddress = header.RetailPlaceAddress
        };
        foreach (var item in input.Items)
        {
            if (item is null)
            {
                return InvalidInput("Заполните данные товара.");
            }

            if (ValidatePurchaseItem(item) is { } invalidItem)
            {
                return invalidItem;
            }

            var itemCurrency = ManualCurrencySettings.NormalizeCode(item.Currency);
            if (item.Currency is not null && !policy.Allows(itemCurrency))
            {
                return InvalidManualCurrency(policy);
            }

            purchase.Items.Add(new Item { Name = item.Name, Quantity = item.Quantity, Price = item.Price, Currency = itemCurrency ?? currency ?? policy.DefaultCurrency, BudgetCategoryId = item.Category?.Id, CategoryState = item.Category is null ? ItemCategoryState.Pending : ItemCategoryState.Confirmed });
        }

        var categoryIds = purchase.Items.Select(item => item.BudgetCategoryId).OfType<Guid>().Distinct().ToArray();
        if (categoryIds.Length > 0 && await db.BudgetCategories.CountAsync(category => category.Kind == BudgetEvents.Purchase && categoryIds.Contains(category.Id), token) != categoryIds.Length)
        {
            return InvalidInput("Выберите существующие категории расходов.");
        }

        if (await purchases.FindWithItemsAsync(input.Id, token) is { } existing)
        {
            return ConfirmPurchaseCreation(existing, purchase);
        }

        try
        {
            await _createPurchase.AddAsync(purchase, token);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteExtendedErrorCode: 1555 })
        {
            return ConfirmPurchaseCreation(await purchases.FindWithItemsAsync(input.Id, token), purchase);
        }

        if (input.Items.Any(item => item.Category is not null))
        {
            events.Queue(default(BudgetChange).AddCreation(purchase.Id, purchase.AddedOn), default);
        }

        return FeatureResults.NoContent();
    }
}
