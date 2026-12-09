using System;
using System.Collections.Generic;

namespace Castar.Statistics;

internal sealed record StatisticsSnapshot(bool HasRecords, int UnconvertedIncomes, int UnconvertedExpenses,
    IReadOnlyList<StatisticsCurrency> Currencies)
{
    public DateOnly? EarliestOperationDate
    {
        get; init;
    }
    public DateTimeOffset? NextOperationUtc
    {
        get; init;
    }
    public DateTimeOffset? RatesValidUntil
    {
        get; init;
    }
}
