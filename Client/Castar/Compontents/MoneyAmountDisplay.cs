using Castar.Extensions;
using Castar.Currency;

namespace Castar.Compontents;

public sealed record MoneyAmountDisplay(string Primary, string? Original)
{
    internal static MoneyAmountDisplay Create(decimal amount, string? currency, decimal? converted = null, string? target = null)
    {
        var original = amount.ToMoneyText(currency);
        return converted is { } value && currency != target && HistoricalExchangeRates.IsCurrencyCode(currency) &&
            HistoricalExchangeRates.IsCurrencyCode(target)
            ? new(value.ToMoneyText(target), original)
            : new(original, null);
    }
}
