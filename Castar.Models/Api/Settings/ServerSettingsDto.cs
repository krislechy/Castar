using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record ServerSettingsDto(bool TelegramEnabled, bool TelegramConfigured, bool ReceiptsEnabled,
    string ReceiptProvider, string[] ReceiptProviders, long Revision)
{
    public bool? NalogConfigured
    {
        get; init;
    }
    public ManualCurrencySettingsDto? ManualCurrency
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SupportsItemCurrencies
    {
        get; init;
    }
    public ReceiptAuthenticationProfileDto[]? ReceiptAuthenticationProfiles
    {
        get; init;
    }
    public int? ReceiptRetryMinutes
    {
        get; init;
    }
    public TelegramPreferencesDto? TelegramPreferences
    {
        get; init;
    }
}
