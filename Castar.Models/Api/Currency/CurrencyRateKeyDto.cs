using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record CurrencyRateKeyDto(string Currency, [property: JsonRequired] DateOnly Date);
