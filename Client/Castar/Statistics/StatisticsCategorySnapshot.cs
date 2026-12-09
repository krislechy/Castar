using Castar.Api;
using System;
using System.Collections.Generic;

namespace Castar.Statistics;

internal sealed record StatisticsCategorySnapshot(IReadOnlyList<StatisticsCategoryAmount> Rows, bool HasRecords,
    long UnconvertedIncomes, long UnconvertedExpenses, IReadOnlyList<BudgetCategoryDto> Categories)
{
    public DateTimeOffset? RatesValidUntil
    {
        get; init;
    }
}
