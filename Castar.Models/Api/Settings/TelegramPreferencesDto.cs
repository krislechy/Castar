using System.Globalization;

namespace Castar.Api;

public sealed record TelegramPreferencesDto(string IncomeCreateEmoji, string IncomeUpdateEmoji,
    string IncomeDeleteEmoji, string PurchaseCreateEmoji, string PurchaseUpdateEmoji,
    string PurchaseDeleteEmoji, string ItemEmoji, long? TestChatId)
{
    public static bool IsValidChatId(long? value) =>
        value is null or (>= -4503599627370495 and <= 4503599627370495 and not 0);

    public bool IsValid() => IsValidChatId(TestChatId) &&
        new[] { IncomeCreateEmoji, IncomeUpdateEmoji, IncomeDeleteEmoji, PurchaseCreateEmoji,
            PurchaseUpdateEmoji, PurchaseDeleteEmoji, ItemEmoji }.All(IsValidEmoji);

    private static bool IsValidEmoji(string? value) => value is not null && value.Length <= 32 &&
        !value.Any(char.IsControl) && StringInfo.ParseCombiningCharacters(value).Length <= 1;
}
