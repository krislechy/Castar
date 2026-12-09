using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Castar.Contents;

public partial class PurchasesContent
{
    private string purchaseSearch = "";
    private bool uncategorizedOnly;

    private void ClearPurchaseSearch_Click(object sender, RoutedEventArgs e)
    {
        PurchaseSearchBox.Clear();
        PurchaseSearchBox.Focus();
    }

    private void PurchaseSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        purchaseSearch = PurchaseSearchBox.Text.Trim();
        if (PurchaseSearchPlaceholder is not null)
        {
            PurchaseSearchPlaceholder.Visibility = purchaseSearch.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        RefreshPurchaseFilter();
    }

    internal void ShowUncategorized()
    {
        PurchaseSearchBox.Clear();
        SetUncategorizedFilter(true);
    }

    private void ClearUncategorizedFilter_Click(object sender, RoutedEventArgs e) => SetUncategorizedFilter(false);

    private void SetUncategorizedFilter(bool enabled)
    {
        if (uncategorizedOnly == enabled)
        {
            return;
        }

        uncategorizedOnly = enabled;
        UncategorizedFilterButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        RefreshPurchaseFilter();
        if (enabled && (activeRequest is not null || purchases.Any(row => row.HasUncategorizedItems is null)))
        {
            dataStale = true;
            if (listeningForChanges)
            {
                _ = RefreshAsync(showProgress: true);
            }
        }
    }

    private void RefreshPurchaseFilter()
    {
        purchaseView?.Refresh();
        UpdatePurchaseDaySeparators();
        UpdateEmptyPurchases();
    }

    private void UpdatePurchaseDaySeparators()
    {
        if (purchaseView is null)
        {
            return;
        }

        var days = purchaseView.OfType<PurchaseRow>().GroupBy(row => row.PurchaseDay);
        foreach (var day in days)
        {
            if (day.Key is null)
            {
                continue;
            }

            var totals = FormatPurchaseTotals(day);
            var excluded = day.Count(row => row.AmountWarning is not null);
            var total = totals.Length > 0 ? string.Join(" · ", totals) : "Итог недоступен";
            var warning = excluded > 0 ? $"Покупок вне итога за день: {excluded} из {day.Count()}." : null;
            var first = true;
            foreach (var row in day)
            {
                row.SetPurchaseDayTotal(first ? total : null, first ? warning : null);
                first = false;
            }
        }
    }

    private bool PurchaseMatches(object item) => item is PurchaseRow row &&
        (!uncategorizedOnly || row.HasUncategorizedItems == true) &&
        (purchaseSearch.Length == 0 ||
            new[] { row.Name, row.OwnerName, row.RetailPlace, row.RetailPlaceAddress, row.Amount.Primary, row.Amount.Original,
                row.AddedOn?.ToString("dd.MM.yyyy HH:mm") }.Any(value =>
                value?.Contains(purchaseSearch, StringComparison.CurrentCultureIgnoreCase) == true));

    private void UpdateEmptyPurchases()
    {
        if (EmptyPurchases is null)
        {
            return;
        }

        EmptyPurchases.Text = (purchaseSearch.Length, uncategorizedOnly) switch
        {
            (not 0, _) => "Ничего не найдено",
            (0, true) => "Нет покупок с товарами без категории",
            _ => "Нет покупок"
        };
        EmptyPurchases.Visibility = hasLoaded && StatusText.Text.Length == 0 && purchaseView?.IsEmpty == true
            ? Visibility.Visible : Visibility.Collapsed;
    }
}
