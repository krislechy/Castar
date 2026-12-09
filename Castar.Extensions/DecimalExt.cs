namespace Castar.Extensions
{
    public static class DecimalExt
    {
        public static decimal RoundToCents(this decimal value)
        {
            return decimal.Round(value, 2, MidpointRounding.AwayFromZero);
        }

        public static string ToMoneyText(this decimal value, string? currency)
        {
            var number = value.ToString("#,0.00##########################", System.Globalization.CultureInfo.CurrentCulture);
            return string.IsNullOrEmpty(currency) ? number : $"{number} {currency}";
        }

        public static string ToRoundedMoneyText(this decimal value, string? currency)
        {
            return value.RoundToCents().ToMoneyText(currency);
        }

        public static string ToCurrency(this decimal value)
        {
            return string.Format("{0:C2}", value);
        }
    }
}
