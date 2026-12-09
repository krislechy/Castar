using System;
using System.Globalization;
using System.Windows.Data;

namespace Castar.Compontents;

public sealed class BudgetCategoryIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        BudgetCategoryIcons.ForKey(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
