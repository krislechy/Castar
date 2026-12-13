using Castar.Api;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Castar.Contents;

public partial class PurchasesContent
{
    private void PurchaseRow_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListViewItem { DataContext: PurchaseRow row } item)
        {
            return;
        }

        if (!item.IsSelected)
        {
            PurchasesList.SelectedItem = row;
        }

        e.Handled = true;
    }

    private void PurchaseRow_RightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (purchaseAction is not null || sender is not ListViewItem { DataContext: PurchaseRow row } item ||
            !(row.CanDelete || row.HasReceiptSource))
        {
            return;
        }

        OpenPurchaseActionMenu((ContextMenu)FindResource("PurchaseRowMenu"), row, item, PlacementMode.MousePoint);
        e.Handled = true;
    }

    private void OpenPurchaseActionMenu(ContextMenu menu, object row, FrameworkElement anchor, PlacementMode placement)
    {
        PurchaseRevisionDto[] selection = [];
        var canPreserveRates = false;
        if (row is PurchaseRow target && PurchasesList.SelectedItems.Contains(target) && PurchasesList.SelectedItems.Count >= 2)
        {
            var selectedPurchases = PurchasesList.SelectedItems.Cast<PurchaseRow>().ToArray();
            if (selectedPurchases.All(purchase => purchase.Source is { CanMerge: true, Revision: not null }))
            {
                selection = selectedPurchases.Select(purchase => new PurchaseRevisionDto(purchase.Id, purchase.Source.Revision!.Value)).ToArray();
                canPreserveRates = selectedPurchases.All(purchase => purchase.Source.RateDate == target.Source.RateDate);
            }
        }

        menu.DataContext = row;
        menu.Tag = new ActionMenuSnapshot(row, connectionRevision, selection, canPreserveRates);
        menu.PlacementTarget = anchor;
        menu.Placement = placement;
        menu.IsOpen = true;
    }

    private async void MergePurchases_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Parent: ContextMenu { Tag: ActionMenuSnapshot { CanMerge: true, CanPreserveRates: true } snapshot } } ||
            GetMenuRow<PurchaseRow>(sender) is not { } target)
        {
            return;
        }

        var message = $"Все товары будут перенесены в покупку «{target.Name}». Остальные выбранные покупки будут удалены.";
        await ConfirmMutationAsync("Объединить покупки", message, "Объединить",
            token => server.MergePurchasesAsync(target.Id, snapshot.Selection, token), source: sender);
    }

    private sealed record ActionMenuSnapshot(object Row, long ConnectionRevision, PurchaseRevisionDto[] Selection, bool CanPreserveRates)
    {
        public bool CanMerge => Selection.Length > 1;

        public string? MergeRestriction => CanMerge && !CanPreserveRates
            ? "Можно объединять покупки за одну дату курса."
            : null;
    }
}
