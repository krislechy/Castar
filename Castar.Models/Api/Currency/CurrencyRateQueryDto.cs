using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record CurrencyRateQueryDto(
    [property: JsonRequired] string Target,
    [property: JsonRequired] CurrencyRateKeyDto[] Rates);
