namespace Castar.Api;

public sealed record CurrencyRateDto(string Currency, DateOnly Date, DateOnly QuotedOn, decimal Rate);