using Castar.Compontents;
using Castar.Api;
using Castar.ServerConnection;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Castar.Contents;

public partial class StatisticsContent
{
    private readonly UncategorizedStatusState uncategorizedStatus = new();
    private CancellationTokenSource? uncategorizedRequest;
    private (DateTime Start, DateTime Finish, string Zone)? uncategorizedPeriod;
    private bool uncategorizedStale = true;
    private int uncategorizedRevision;

    private void UncategorizedPurchases_Click(object sender, RoutedEventArgs e) =>
        UncategorizedRequested?.Invoke(BudgetEvents.Purchase);

    private void UncategorizedIncomes_Click(object sender, RoutedEventArgs e) =>
        UncategorizedRequested?.Invoke(BudgetEvents.Income);

    private void CancelUncategorized()
    {
        var previous = uncategorizedRequest;
        uncategorizedRequest = null;
        previous?.Cancel();
        if (previous is not null)
        {
            uncategorizedStale = true;
        }

        uncategorizedStatus.Update(false, uncategorizedStatus.IsAvailable,
            uncategorizedStatus.Purchases, uncategorizedStatus.Incomes, uncategorizedStatus.Message);
    }

    private async Task EnsureUncategorizedAsync()
    {
        if (!listeningForChanges || periodSelector is not { HasCompleteRange: true })
        {
            return;
        }

        var range = Dates.RangeDate;
        if (range.StartDate > range.EndDate)
        {
            return;
        }

        var period = (range.StartDate, range.EndDate, settings.DisplayTimeZoneId);
        if (uncategorizedPeriod != period)
        {
            CancelUncategorized();
            uncategorizedPeriod = period;
            uncategorizedStale = true;
            uncategorizedStatus.Update(false, false);
        }
        if (!uncategorizedStale || uncategorizedRequest is not null)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        uncategorizedRequest = request;
        uncategorizedStale = false;
        var version = uncategorizedRevision;
        uncategorizedStatus.Update(true, uncategorizedStatus.IsAvailable,
            uncategorizedStatus.Purchases, uncategorizedStatus.Incomes);
        try
        {
            var counts = await server.GetUncategorizedCountsAsync(range.StartDate, range.EndDate, request.Token);
            if (request != uncategorizedRequest || request.IsCancellationRequested || version != uncategorizedRevision)
            {
                return;
            }

            if (counts is { } available)
            {
                uncategorizedStatus.Update(false, true, available.Purchases, available.Incomes);
            }
            else
            {
                uncategorizedStatus.Update(false, false, message: "Требуется обновление сервера.");
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (request == uncategorizedRequest)
            {
                uncategorizedStale = true;
                uncategorizedStatus.Update(false, false, message: CastarServerClient.DescribeError(error));
            }
        }
        finally
        {
            if (request == uncategorizedRequest)
            {
                uncategorizedRequest = null;
                if (version != uncategorizedRevision)
                {
                    uncategorizedStale = true;
                    _ = EnsureUncategorizedAsync();
                }
            }
        }
    }
}
