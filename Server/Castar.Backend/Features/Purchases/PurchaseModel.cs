using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Shared.ApiInput;

namespace Castar.Backend.Features.Purchases;

public static class PurchaseModel
{
    public static FeatureResult? ValidatePurchase(PurchaseWriteDto input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 400)
        {
            return InvalidInput("Укажите название покупки длиной до 400 символов.");
        }

        if (input.RetailPlace is { Length: > 400 } || input.RetailPlaceAddress is { Length: > 400 })
        {
            return InvalidInput("Название магазина и адрес могут содержать до 400 символов каждое.");
        }

        return null;
    }

    public static FeatureResult? ValidatePurchaseItem(PurchaseItemWriteDto input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 400)
        {
            return InvalidInput("Укажите название товара длиной до 400 символов.");
        }

        if (!double.IsFinite(input.Quantity) || Math.Abs(input.Quantity) >= 1_000_000 || (decimal)input.Quantity == 0)
        {
            return InvalidInput("Укажите ненулевое количество меньше 1 000 000 по модулю.");
        }

        const decimal priceLimit = 10000000000000000000000m;
        if (input.Price <= -priceLimit || input.Price >= priceLimit)
        {
            return InvalidInput("Укажите допустимую цену товара.");
        }

        return null;
    }

    public static FeatureResult PurchaseMutation(PurchaseMutationResult result) => result switch
    {
        PurchaseMutationResult.Applied or PurchaseMutationResult.Unchanged => FeatureResults.NoContent(),
        PurchaseMutationResult.NotFound => FeatureResults.NotFound(),
        PurchaseMutationResult.UnsupportedItemCurrency => ItemCurrencyClientRequired(),
        PurchaseMutationResult.ItemCurrencyInUse => InvalidInput("Для этой покупки валюту можно изменить в товарах."),
        PurchaseMutationResult.FiscalCurrency => InvalidInput("Валюту фискального чека определяет поставщик чека."),
        PurchaseMutationResult.FiscalItemAddition => InvalidInput("В фискальный чек нельзя добавлять товары."),
        PurchaseMutationResult.FiscalItemDeletion => InvalidInput("Из фискального чека нельзя удалять товары."),
        PurchaseMutationResult.FiscalItemAmounts => InvalidInput("Цену и количество товара из фискального чека изменить нельзя."),
        PurchaseMutationResult.Conflict => FeatureResults.Conflict(title: "Покупка уже изменилась", detail: "Обновите данные и повторите действие."),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };
    public static FeatureResult ItemCurrencyClientRequired() => FeatureResults.Conflict(title: "Требуется обновление клиента", detail: "Обновите Castar для работы с валютами товаров.");
    public static PurchaseDto PurchaseDtoFrom(
        Purchase purchase,
        PurchaseOwnerDto? owner,
        IEnumerable<Item> lines,
        bool deferItems,
        IReadOnlyDictionary<Guid, BudgetCategoryDto>? itemCategories = null,
        (decimal Amount, string? Currency)[]? amounts = null)
    {
        var snapshot = deferItems && purchase.Revision == 0 ? null : FiscalReceiptSnapshot.Read(purchase.OriginalReceiptSnapshot);
        var originalLines = snapshot?.Items.ToHashSet();
        bool LineChanged(Item item) => originalLines is not null && !originalLines.Contains(FiscalReceiptLine.Capture(item));
        var items = Array.Empty<PurchaseItemDto>();
        if (!deferItems)
        {
            items = lines.Select(item =>
            {
                var category = item.BudgetCategoryId is { } categoryId ? itemCategories?.GetValueOrDefault(categoryId) : null;
                return new PurchaseItemDto(item.Id, item.Name, null, item.Quantity, item.Price, item.Sum)
                {
                    BudgetCategoryId = item.BudgetCategoryId,
                    Currency = item.Currency,
                    BudgetCategoryName = category?.Name,
                    BudgetCategoryIconKey = BudgetCategoryIconKeys.Canonicalize(BudgetEvents.Purchase, category?.IconKey),
                    CategoryConfirmed = item.CategoryState == ItemCategoryState.Confirmed,
                    IsEdited = LineChanged(item)
                };
            })
                .ToArray();
        }

        amounts ??= purchase.GetAmountsByCurrency();
        var scalar = amounts.Length == 1 ? amounts[0] : (Amount: 0m, Currency: (string?)null);
        var isFiscal = PurchaseFacts.IsFiscalReceipt(purchase);
        return new(purchase.Id, purchase.UserId, purchase.Name, scalar.Amount, scalar.Currency, purchase.MessageId, purchase.AddedOn is { } date ? BudgetTime.InZone(date, BudgetTime.Belgrade) : null, purchase.RetailPlace, purchase.RetailPlaceAddress, items)
        {
            ReceiptDate = purchase.ReceiptDate,
            AddedOnUtc = purchase.AddedOn is { } dateUtc ? BudgetTime.AsUtc(dateUtc) : null,
            RateDate = purchase.RateDate,
            Revision = purchase.Revision,
            IsTechnical = purchase.IsTechnical,
            HasReceiptSource = PurchaseFacts.HasReceiptSource(purchase),
            IsFiscalReceipt = isFiscal,
            CanMerge = PurchaseAggregate.CanMerge(purchase),
            SupportsCurrencyEdit = false,
            SupportsItemCurrencyEdit = !isFiscal,
            AmountsByCurrency = amounts.Length > 1 ? amounts.Select(amount => new PurchaseAmountDto(amount.Amount, amount.Currency))
            .ToArray() : null,
            Owner = owner,
            ItemsDeferred = deferItems,
            IsEdited = snapshot is not null && (snapshot.HeaderChanged(purchase, scalar) || snapshot.Items.Length != lines.Count() || lines.Any(LineChanged))
        };
    }

    public static FeatureResult ConfirmPurchaseCreation(Purchase? existing, Purchase requested)
    {
        if (existing is { MessageId: 0, RawData: null, OriginalReceiptSnapshot: null } && existing.UserId == requested.UserId && existing.AddedOn == requested.AddedOn && existing.Name == requested.Name && existing.RetailPlace == requested.RetailPlace && existing.RetailPlaceAddress == requested.RetailPlaceAddress && existing.Items.Count == requested.Items.Count && existing.Items.Zip(requested.Items)
            .All(pair => pair.First.Name == pair.Second.Name && pair.First.Quantity == pair.Second.Quantity && pair.First.Price == pair.Second.Price && pair.First.Currency == pair.Second.Currency && (pair.Second.CategoryState != ItemCategoryState.Confirmed || pair.Second.BudgetCategoryId is null || pair.First.CategoryState == ItemCategoryState.Confirmed && pair.First.BudgetCategoryId == pair.Second.BudgetCategoryId)))
        {
            return FeatureResults.NoContent();
        }

        return PurchaseMutation(PurchaseMutationResult.Conflict);
    }

    public static FeatureResult CompleteManualCategoryWrite(
        PurchaseMutationResult result,
        CategorySelectionDto? selection,
        CastarDbContext db,
        Guid purchaseId,
        IBudgetEvents events)
    {
        // A category write uses an explicit transaction with its history. The save interceptor skips it.
        if (selection is not null && result == PurchaseMutationResult.Applied)
        {
            var purchase = db.Purchases.Local.FirstOrDefault(purchase => purchase.Id == purchaseId);
            events.Queue(default(BudgetChange).AddChange(purchase?.AddedOn), default);
        }

        return PurchaseMutation(result);
    }

    public static async Task<IReadOnlyDictionary<Guid, BudgetCategoryDto>> ReadItemCategories(
        CastarDbContext db,
        IEnumerable<Item> items,
        CancellationToken token)
    {
        var categoryIds = items.Select(item => item.BudgetCategoryId).OfType<Guid>().Distinct().ToArray();
        return categoryIds.Length == 0 ? new Dictionary<Guid, BudgetCategoryDto>() : await db.BudgetCategories.AsNoTracking()
            .Where(category => categoryIds.Contains(category.Id))
            .Select(category => new BudgetCategoryDto(category.Id, category.Kind, category.Name, category.IconKey, null))
            .ToDictionaryAsync(category => category.Id, token);
    }
}
