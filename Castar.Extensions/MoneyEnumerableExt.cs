namespace Castar.Extensions;

public static class MoneyEnumerableExt
{
    public static IEnumerable<string> ToMoneyGroups(this IEnumerable<(decimal Amount, string? Currency)> amounts)
    {
        return amounts.GroupBy(amount => amount.Currency)
            .Select(group => group.Sum(amount => amount.Amount).ToMoneyText(group.Key));
    }

    public static string ToMoneyText(this IEnumerable<(decimal Amount, string? Currency)> amounts)
    {
        return string.Join(" · ", amounts.ToMoneyGroups());
    }
}
