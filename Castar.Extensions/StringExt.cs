using System.Globalization;

namespace Castar.Extensions
{
    public static class StringExt
    {
        public static string? TrimToNull(this string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        public static decimal? ToDecimal(this string value)
        {
            value = value.Replace(",", ".");
            var isDecimal = decimal.TryParse(value, NumberStyles.Currency, CultureInfo.InvariantCulture, out var @decimal);
            if (isDecimal)
            {
                return @decimal;
            }
            return null;
        }
    }
}
