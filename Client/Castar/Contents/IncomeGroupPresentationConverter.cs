using System;
using System.Collections;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Globalization;

namespace Castar.Contents;

public sealed class IncomeGroupPresentationConverter : IValueConverter, IMultiValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (parameter?.ToString() == "prefix")
        {
            return value is decimal amount && amount > 0 ? "+" : "";
        }

        var count = value is int number ? number : 0;
        var remainder = count % 100;
        var suffix = remainder is >= 11 and <= 14 ? "записей" : (count % 10) switch
        {
            1 => "запись",
            >= 2 and <= 4 => "записи",
            _ => "записей"
        };
        return $"{count} {suffix}";
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var rows = (values.FirstOrDefault() as IEnumerable)?.OfType<IncomeDisplayRow>().ToArray() ?? [];
        if (parameter?.ToString() == "warning")
        {
            return rows.Any(row => row.AggregateAmount is null) ? Visibility.Visible : Visibility.Collapsed;
        }

        var total = IncomeDisplayRow.FormatTotals(rows);
        return total.Length == 0 ? "—" : total;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
