using Castar.Models.DataBase;
using Castar.Models.SettingsModel;

namespace Castar.Backend.Features.Shared;

public static class ApiInput
{
    public static FeatureResult InvalidManualCurrency(ManualCurrencySettings policy) => InvalidInput($"Доступные валюты: {string.Join(", ", policy.Currencies)}.");
    public static FeatureResult InvalidInput(string message) => FeatureResults.Invalid(message);
    public static bool TryReadRange(
        DateTime start,
        DateTime finish,
        DateTimeOffset? startUtc,
        DateTimeOffset? finishUtc,
        out DateTime first,
        out DateTime last)
    {
        var validStart = TryReadTime(start, startUtc, out first, allowExtremes: true);
        var validFinish = TryReadTime(finish, finishUtc, out last, allowExtremes: true);
        return startUtc.HasValue == finishUtc.HasValue && validStart && validFinish && first <= last;
    }

    public static bool TryReadTime(
        DateTime legacy,
        DateTimeOffset? utc,
        out DateTime time,
        DateTime? current = null,
        bool allowExtremes = false)
    {
        time = default;
        if (utc is { } instant)
        {
            time = instant.UtcDateTime;
            return allowExtremes || time != default;
        }

        legacy = DateTime.SpecifyKind(legacy, DateTimeKind.Unspecified);
        if ((!allowExtremes && legacy == default) || BudgetTime.Belgrade.IsInvalidTime(legacy))
        {
            return false;
        }

        time = current is { } existing && BudgetTime.InZone(existing, BudgetTime.Belgrade) == legacy ? BudgetTime.AsUtc(existing) : BudgetTime.FromLocal(legacy, BudgetTime.Belgrade);
        return true;
    }
}
