using Castar.Api;
using Castar.Compontents;
using Castar.Currency;
using Castar.Extensions;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace Castar.Contents;

internal sealed class PurchaseRow : INotifyPropertyChanged
{
    private readonly IReadOnlyList<PurchaseAmountDto> nativeAmounts;

    public PurchaseRow(PurchaseDto source, string target,
        IReadOnlyDictionary<(string Currency, DateOnly Date), decimal> rates, byte[]? ownerAvatar)
    {
        Source = source;
        Target = target;
        OwnerAvatar = ownerAvatar;
        nativeAmounts = NativeAmounts(source);
        var date = OperationDate(source);
        var amounts = nativeAmounts.Select(amount =>
            (amount.Amount, amount.Currency, Rate: RateFor(amount.Currency, date, target, rates))).ToArray();
        foreach (var amount in amounts)
        {
            AmountWarning = GetAmountWarning(amount.Currency, date, target, amount.Rate);
            if (AmountWarning is not null)
            {
                break;
            }
        }

        if (amounts.Length == 1)
        {
            var amount = amounts[0];
            DisplayTotal = ConvertAmount(amount.Amount, amount.Currency, target, amount.Rate);
            Amount = FormatAmount(amount.Amount, amount.Currency, target, amount.Rate);
        }
        else
        {
            var original = nativeAmounts.Select(amount => (amount.Amount, amount.Currency)).ToMoneyText();
            if (target.Length == 0 || AmountWarning is not null)
            {
                Amount = new(original, null);
            }
            else
            {
                DisplayTotal = amounts.Sum(amount => ConvertAmount(amount.Amount, amount.Currency, target, amount.Rate));
                Amount = new(DisplayTotal.ToMoneyText(target), original);
            }
        }

        Items = source.Items.Select(item =>
        {
            var currency = item.Currency ?? source.Currency;
            var rate = RateFor(currency, date, target, rates);
            return new PurchaseItemRow(source.Id, item, ItemCurrencyFallback, source.Revision, source.SupportsItemCurrencyEdit,
                IsFiscalReceipt,
                FormatAmount(item.Price, currency, target, rate), FormatAmount(item.Sum, currency, target, rate),
                GetAmountWarning(currency, date, target, rate) is null ? ConvertAmount(item.Sum, currency, target, rate) : null,
                target.Length == 0 ? currency : target);
        }).ToArray();
        UncategorizedItemCount = source.Items.Count(item => item.BudgetCategoryId is null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public PurchaseDto Source
    {
        get;
    }
    public string Target
    {
        get;
    }
    public Guid Id => Source.Id;
    public string Name => Source.Name;
    public bool IsEdited => Source.IsEdited;
    public string? OwnerName => Source.Owner?.Name;
    public byte[]? OwnerAvatar
    {
        get; private set;
    }
    public bool CanDelete => Source.Revision.HasValue;
    public bool CanAddItems => CanDelete && !IsFiscalReceipt;
    public string? AddItemRestriction
    {
        get
        {
            if (IsFiscalReceipt)
            {
                return "Состав покупки загружен из фискального чека. Добавлять товары в него нельзя.";
            }

            return CanDelete ? null : "Сервер не передал версию покупки. Обновите список перед добавлением товара.";
        }
    }

    private bool IsFiscalReceipt => Source.IsFiscalReceipt || Source.ReceiptDate.HasValue;
    public bool HasReceiptSource => Source.HasReceiptSource;
    public string? ItemCurrencyFallback => Source.Currency ?? (nativeAmounts.Count == 1 ? nativeAmounts[0].Currency : null);
    public DateTime? AddedOn => Source.AddedOn;
    public DateOnly? PurchaseDay => AddedOn is { } time ? DateOnly.FromDateTime(time) : null;
    public string? PurchaseDayLabel => PurchaseDay?.Day.ToString();
    public bool StartsPurchaseDay => DayTotal is not null;
    public string? DayTotal
    {
        get; private set;
    }
    public string? DayTotalWarning
    {
        get; private set;
    }
    public string? RetailPlace => string.IsNullOrWhiteSpace(Source.RetailPlace) ? null : Source.RetailPlace;
    public string? RetailPlaceAddress => string.IsNullOrWhiteSpace(Source.RetailPlaceAddress) ? null : Source.RetailPlaceAddress;
    public decimal DisplayTotal
    {
        get;
    }
    public MoneyAmountDisplay Amount
    {
        get;
    }
    public string? AmountWarning
    {
        get;
    }
    public int UncategorizedItemCount
    {
        get;
    }
    public bool? HasUncategorizedItems => Source.HasUncategorizedItems ??
        (Source.ItemsDeferred ? null : UncategorizedItemCount > 0);

    public PurchaseItemRow[] Items
    {
        get;
    }

    public IEnumerable<(decimal? Amount, string? Currency)> SelectionAmounts() => Target.Length == 0
        ? nativeAmounts.Select(amount => ((decimal?)amount.Amount, amount.Currency))
        : [(AmountWarning is null ? DisplayTotal : null, Target)];

    public bool EquivalentTo(PurchaseRow other) => Target == other.Target && Amount == other.Amount
        && AmountWarning == other.AmountWarning
        && (Source with
        {
            Items = other.Source.Items,
            AmountsByCurrency = other.Source.AmountsByCurrency
        }) == other.Source
        && nativeAmounts.SequenceEqual(other.nativeAmounts) && Items.SequenceEqual(other.Items);

    public void SetOwnerAvatar(byte[]? image)
    {
        if (OwnerAvatar.AsSpan().SequenceEqual(image))
        {
            return;
        }

        OwnerAvatar = image;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OwnerAvatar)));
    }

    public void SetPurchaseDayTotal(string? total, string? warning)
    {
        if (DayTotal == total && DayTotalWarning == warning)
        {
            return;
        }

        var startsDayChanged = StartsPurchaseDay != (total is not null);
        DayTotal = total;
        DayTotalWarning = warning;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DayTotal)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DayTotalWarning)));
        if (startsDayChanged)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StartsPurchaseDay)));
        }
    }

    private static string? GetAmountWarning(string? currency, DateOnly? operationDate, string target, decimal? rate)
    {
        if (!HistoricalExchangeRates.IsCurrencyCode(currency))
        {
            return "Валюта отсутствует или недействительна.";
        }

        if (target.Length == 0 || rate.HasValue)
        {
            return null;
        }

        return operationDate is { } date
            ? $"Нет курса {currency} → {target} на {date:dd.MM.yyyy}."
            : $"Нет даты покупки для курса {currency} → {target}.";
    }

    private static decimal ConvertAmount(decimal amount, string? source, string target, decimal? rate) =>
        rate is { } value && source != target ? HistoricalExchangeRates.ConvertAmount(amount, value) : amount;

    private static MoneyAmountDisplay FormatAmount(decimal amount, string? source, string target, decimal? rate) =>
        MoneyAmountDisplay.Create(amount, source, rate.HasValue ? ConvertAmount(amount, source, target, rate) : null, target);

    internal static IEnumerable<(string? Currency, DateOnly Date)> RateKeys(PurchaseDto purchase)
    {
        if (OperationDate(purchase) is not { } date)
        {
            return [];
        }

        return NativeAmounts(purchase).Select(amount => amount.Currency)
            .Concat(purchase.Items.Select(item => item.Currency ?? purchase.Currency))
            .Select(currency => (currency, date));
    }

    private static DateOnly? OperationDate(PurchaseDto purchase) => purchase.RateDate ?? purchase.ReceiptDate
        ?? (purchase.AddedOn is { } date ? DateOnly.FromDateTime(date) : null);

    private static IReadOnlyList<PurchaseAmountDto> NativeAmounts(PurchaseDto purchase) =>
        purchase.AmountsByCurrency ?? [new(purchase.TotalSum, purchase.Currency)];

    private static decimal? RateFor(string? currency, DateOnly? date, string target,
        IReadOnlyDictionary<(string Currency, DateOnly Date), decimal> rates)
    {
        if (target.Length != 0 && target == currency)
        {
            return 1m;
        }

        return currency is not null && date is { } day && rates.TryGetValue((currency, day), out var rate) ? rate : null;
    }
}
