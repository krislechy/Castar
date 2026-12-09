using System;

namespace Castar.Statistics;

internal sealed record StatisticsDailyPoint(DateOnly Date, decimal? Income, decimal? Expenses);
