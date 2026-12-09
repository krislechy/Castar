using System;

namespace Castar.Statistics;

internal sealed record StatisticsCategoryAmount(bool IsIncome, Guid? CategoryId, string CategoryName, string? IconKey,
    string Currency, decimal? Amount, long UnconvertedCount);
