using Castar.Compontents;
using Castar.ServerConnection;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Castar.Contents;

public partial class PurchasesContent
{
    private CancellationTokenSource? detailsRequest;
    private PurchaseRow? detailsFor;
    private PurchaseRow? loadingDetailsFor;

    private async void PurchasesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (applyingPurchases || !ReferenceEquals(e.Source, sender))
        {
            return;
        }

        UpdatePurchaseSelection();
        await LoadSelectionAsync();
    }

    private void UpdatePurchaseSelection()
    {
        SelectionAmount.Show(SelectionTotal, SelectionTotalText, PurchasesList.SelectedItems.OfType<PurchaseRow>()
            .SelectMany(row => row.SelectionAmounts()));
        UpdatePurchaseItemQueueStatus();
    }

    private void ItemsSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, sender))
        {
            return;
        }

        SelectionAmount.Show(GoodsSelectionTotal, GoodsSelectionTotalText, ItemsList.SelectedItems.OfType<PurchaseItemRow>()
            .Select(row => (row.SelectionTotal, row.SelectionCurrency)));
    }

    private void CancelDetails()
    {
        var previous = detailsRequest;
        detailsRequest = null;
        loadingDetailsFor = null;
        previous?.Cancel();
        if (DetailsPanel.Tag is DetailStatus { IsLoading: true })
        {
            DetailsPanel.Tag = null;
        }
    }

    private async Task LoadSelectionAsync()
    {
        UpdatePurchaseClassificationButton();
        var selected = PurchasesList.SelectedItem as PurchaseRow;
        if (selected is not null && (selected == detailsFor || selected == loadingDetailsFor))
        {
            return;
        }

        CancelDetails();
        DetailsPanel.Tag = null;
        if (selected is not { Source.ItemsDeferred: true })
        {
            detailsFor = selected;
            DetailsPanel.DataContext = selected;
            return;
        }

        if (DetailsPanel.DataContext is not PurchaseRow displayed || displayed.Id != selected.Id)
        {
            detailsFor = null;
            DetailsPanel.DataContext = selected;
        }
        if (!listeningForChanges)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        detailsRequest = request;
        loadingDetailsFor = selected;
        if (detailsFor is null)
        {
            DetailsPanel.Tag = new DetailStatus(true, "");
        }

        try
        {
            var detail = await server.GetPurchaseDetailsAsync(selected.Id, request.Token);
            if (request == detailsRequest && !request.IsCancellationRequested)
            {
                var views = await ConvertPurchasesAsync([detail], selected.Target, request.Token);
                if (request != detailsRequest || request.IsCancellationRequested)
                {
                    return;
                }

                var row = views[0];
                row.SetOwnerAvatar(selected.OwnerAvatar);
                if (DetailsPanel.DataContext is not PurchaseRow rendered || !rendered.EquivalentTo(row))
                {
                    DetailsPanel.DataContext = row;
                }

                detailsFor = selected;
            }
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (request == detailsRequest && IsAccessDenied(error))
            {
                ShowAccessDenied(error);
            }
            else if (request == detailsRequest && !request.IsCancellationRequested && detailsFor is null)
            {
                DetailsPanel.Tag = new DetailStatus(false, CastarServerClient.DescribeError(error));
            }
        }
        finally
        {
            if (request == detailsRequest)
            {
                detailsRequest = null;
                loadingDetailsFor = null;
                if (DetailsPanel.Tag is DetailStatus { IsLoading: true })
                {
                    DetailsPanel.Tag = null;
                }
            }
        }
    }

    private sealed record DetailStatus(bool IsLoading, string Message);
}
