using System.Collections.Generic;

namespace Castar.Statistics;

internal sealed record StatisticsCurrency(string Currency, decimal? Income, decimal? Expenses, decimal? Balance)
{
    public IReadOnlyList<StatisticsRemainingPoint> RemainingPoints { get; init; } = [];
    public string RemainingWarning { get; init; } = "";
    public IReadOnlyList<StatisticsDailyPoint> DailyPoints { get; init; } = [];
    public IReadOnlyList<StatisticsPoint> MonthlyPoints { get; init; } = [];
}
