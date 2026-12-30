using System.Windows;
using System.Windows.Controls;

namespace Castar.Compontents;

public partial class MoneyAmount : UserControl
{
    public static readonly DependencyProperty PrefixProperty =
        DependencyProperty.Register(nameof(Prefix), typeof(string), typeof(MoneyAmount), new PropertyMetadata(""));

    public string Prefix
    {
        get => (string)GetValue(PrefixProperty);
        set => SetValue(PrefixProperty, value);
    }

    public static readonly DependencyProperty DisplayProperty =
        DependencyProperty.Register(nameof(Display), typeof(MoneyAmountDisplay), typeof(MoneyAmount));

    public MoneyAmountDisplay? Display
    {
        get => (MoneyAmountDisplay?)GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
    }

    public static readonly DependencyProperty AmountAlignmentProperty =
        DependencyProperty.Register(nameof(AmountAlignment), typeof(TextAlignment), typeof(MoneyAmount),
            new PropertyMetadata(TextAlignment.Right));

    public TextAlignment AmountAlignment
    {
        get => (TextAlignment)GetValue(AmountAlignmentProperty);
        set => SetValue(AmountAlignmentProperty, value);
    }

    public static readonly DependencyProperty UseForegroundForOriginalProperty =
        DependencyProperty.Register(nameof(UseForegroundForOriginal), typeof(bool), typeof(MoneyAmount));

    public bool UseForegroundForOriginal
    {
        get => (bool)GetValue(UseForegroundForOriginalProperty);
        set => SetValue(UseForegroundForOriginalProperty, value);
    }

    public MoneyAmount() => InitializeComponent();
}
