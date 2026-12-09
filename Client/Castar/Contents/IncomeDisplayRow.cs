using Castar.Extensions;
using Castar.Compontents;
using Castar.Models.DataBase;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Castar.Contents;

internal sealed record IncomeDisplayRow(
    Income Income, MoneyAmountDisplay Amount, decimal? AggregateAmount, string? AggregateCurrency, DateTime DisplayDate = default)
{
    public IncomeCategoryGroup Category { get; init; } = IncomeCategoryGroup.Uncategorized;
    internal static string FormatTotals(IEnumerable<IncomeDisplayRow> rows) => rows
        .Where(row => row.AggregateAmount.HasValue).Select(row => (row.AggregateAmount!.Value, row.AggregateCurrency)).ToMoneyText();
}
