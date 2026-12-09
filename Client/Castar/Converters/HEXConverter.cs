using System;
using System.Globalization;
using System.Windows.Data;

namespace Castar.Converters
{
    public class HEXConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is System.Drawing.Color color ? System.Drawing.ColorTranslator.ToHtml(color) : -1;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string html)
            {
                return -1;
            }

            try
            {
                return System.Drawing.ColorTranslator.FromHtml(html);
            }
            catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
            {
                return -1;
            }
        }
    }
}
