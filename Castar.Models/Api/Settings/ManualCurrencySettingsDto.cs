using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record ManualCurrencySettingsDto(
    [property: JsonRequired] string DefaultCurrency,
    [property: JsonRequired] string[] Currencies);
