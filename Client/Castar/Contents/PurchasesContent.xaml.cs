using Castar.Extensions;
using Castar.Api;
using Castar.Compontents;
using Castar.Currency;
using Castar.ServerConnection;
using Castar.Settings;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Castar.Contents;

public partial class PurchasesContent : UserControl
{
    private readonly CastarServerClient server;
    private readonly ClientSettings settings;
    private readonly HistoricalExchangeRates exchangeRates;
    private readonly ExpenseCategorizationService? categorization;
    private readonly PeriodClassification classification;
    private bool listeningForChanges;
    private readonly ObservableCollection<PurchaseRow> purchases = [];
    private ICollectionView? purchaseView;
    private CancellationTokenSource? activeRequest;
    private CancellationTokenSource? comparisonRequest;
    private readonly PeriodComparison comparison = new(increaseIsFavorable: false);
    private long connectionRevision;
    private bool hasLoaded;
    private bool refreshPending;
    private bool dataStale = true;
    private bool applyingPurchases;
    private Guid? notificationTarget;
    private SelectorRangeDates? periodSelector;
    internal SelectorRangeDates Dates => periodSelector
        ?? throw new InvalidOperationException("Период рабочего пространства ещё не подключён.");

    internal void BindPeriodSelector(SelectorRangeDates selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (ReferenceEquals(periodSelector, selector))
        {
            return;
        }

        if (periodSelector is not null)
        {
            periodSelector.DateRangeChanged -= Dates_DateRangeChanged;
        }

        periodSelector = selector;
        selector.DateRangeChanged += Dates_DateRangeChanged;
        dataStale = true;
    }

    public PurchasesContent(CastarServerClient server, ClientSettings settings, HistoricalExchangeRates exchangeRates,
        ExpenseCategorizationService? categorization = null)
    {
        this.server = server;
        this.settings = settings;
        this.exchangeRates = exchangeRates;
        this.categorization = categorization;
        InitializeComponent();
        classification = new(ClassificationButton, server, settings, categorization, BudgetEvents.Purchase, "Покупки");
        DetailsPanel.DataContextChanged += (_, _) =>
        {
            UpdatePurchaseClassificationButton();
            UpdatePurchaseItemQueueStatus();
        };
        UpdatePurchaseClassificationButton();
        ExpenseComparison.DataContext = comparison;
        SelectionAmount.EnableSelectAll(PurchasesList);
        SelectionAmount.EnableSelectAll(ItemsList);
        purchaseView = CollectionViewSource.GetDefaultView(purchases);
        purchaseView.Filter = PurchaseMatches;
        PurchasesList.ItemsSource = purchaseView;
        server.ConnectionChanged += Server_ConnectionChanged;
        settings.PropertyChanged += Settings_PropertyChanged;
    }

    private async void Purchases_Loaded(object sender, RoutedEventArgs e) => await StartListeningAsync();

    private void Purchases_Unloaded(object sender, RoutedEventArgs e) => StopListening();

    private async void Purchases_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded && IsVisible)
        {
            await StartListeningAsync();
        }
        else
        {
            StopListening();
        }
    }

    private async Task StartListeningAsync()
    {
        if (!IsVisible || listeningForChanges || periodSelector is null)
        {
            return;
        }

        listeningForChanges = true;
        if (pendingPurchaseItems is null)
        {
            ResumePurchaseItemQueue();
        }

        if (dataStale)
        {
            await RefreshAsync(showProgress: true);
        }
        else
        {
            classification.Refresh(Dates.RangeDate.StartDate, Dates.RangeDate.EndDate, force: false);
            await LoadSelectionAsync();
        }
    }

    private void StopListening()
    {
        listeningForChanges = false;
        if (comparisonRequest is not null)
        {
            dataStale = true;
        }

        CancelRefresh();
        Progress.IsLoading = false;
        purchaseAction?.Cancel();
        CancelDetails();
    }

    private async void Dates_DateRangeChanged(object? sender, EventArgs e)
    {
        dataStale = true;
        if (!Dates.HasCompleteRange && !listeningForChanges)
        {
            classification.Clear();
        }

        if (!listeningForChanges)
        {
            return;
        }

        if (Dates.HasCompleteRange)
        {
            ClearPurchases();
        }

        await RefreshAsync();
    }

    private async void Server_ConnectionChanged(object? sender, EventArgs e)
    {
        classification.Clear();
        notificationTarget = null;
        connectionRevision++;
        purchaseAction?.Cancel();
        CancelRefresh();
        dataStale = true;
        ClearPurchases();
        ResumePurchaseItemQueue();
        if (listeningForChanges)
        {
            await RefreshAsync();
        }
    }

    private async void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ClientSettings.LocalAi))
        {
            UpdatePurchaseClassificationButton();
        }

        if (e.PropertyName is not (nameof(ClientSettings.DisplayCurrency) or nameof(ClientSettings.DisplayTimeZoneId)))
        {
            return;
        }

        if (e.PropertyName == nameof(ClientSettings.DisplayCurrency))
        {
            RefreshRecurringPurchasesAfterServerChange();
        }

        dataStale = true;
        hasLoaded = false;
        if (listeningForChanges)
        {
            await RefreshAsync();
        }
    }

    private void ClearPurchases()
    {
        avatarRequest?.Cancel();
        hasLoaded = false;
        ShowPurchases([], "");
        comparison.SetComparison(null, settings.DisplayCurrency);
        _ = LoadSelectionAsync();
        ShowStatus("");
        Progress.IsLoading = false;
    }

    private void CancelRefresh()
    {
        refreshPending = false;
        comparisonRequest?.Cancel();
        var previous = activeRequest;
        activeRequest = null;
        previous?.Cancel();
    }

    internal Task RefreshAfterServerChangeAsync()
    {
        dataStale = true;
        if (!listeningForChanges)
        {
            return Task.CompletedTask;
        }

        if (activeRequest is null)
        {
            return RefreshAsync();
        }

        refreshPending = true;
        return Task.CompletedTask;
    }

    internal void ShowDay(DateOnly day)
    {
        SetUncategorizedFilter(false);
        notificationTarget = null;
        Dates.RangeDate = new RangeDate(day.ToDateTime(TimeOnly.MinValue), day.ToDateTime(TimeOnly.MinValue));
    }

    private async Task RefreshAsync(bool showProgress = false)
    {
        CancelRefresh();
        dataStale = true;
        if (!Dates.HasCompleteRange)
        {
            classification.Clear();
            ClearPurchases();
            return;
        }
        var range = Dates.RangeDate;
        var target = settings.DisplayCurrency;
        if (!hasLoaded)
        {
            comparison.SetComparison(null, target);
        }

        if (range.StartDate > range.EndDate)
        {
            ShowStatus("Дата начала позже даты окончания.");
            Progress.IsLoading = false;
            return;
        }
        classification.Refresh(range.StartDate, range.EndDate);

        using var request = new CancellationTokenSource();
        activeRequest = request;
        Progress.IsLoading = showProgress || !hasLoaded;
        try
        {
            var rows = await server.GetPurchaseSummariesAsync(range.StartDate, range.EndDate, request.Token,
                requireCategoryCoverage: uncategorizedOnly);
            if (request != activeRequest || refreshPending)
            {
                return;
            }

            rows = rows.OrderByDescending(purchase => purchase.AddedOn?.Date)
                .ThenByDescending(purchase => purchase.AddedOnUtc?.UtcDateTime ?? purchase.AddedOn)
                .ThenByDescending(purchase => purchase.Id).ToArray();
            var views = await ConvertPurchasesAsync(rows, target, request.Token);
            if (request != activeRequest || refreshPending)
            {
                return;
            }

            dataStale = false;
            ShowPurchases(views, target);
            _ = RefreshComparisonAsync(views, range, target);
            hasLoaded = true;
            ShowStatus("");
            _ = RefreshOwnerAvatarsAsync(rows);
            SelectNotificationTarget();
            notificationTarget = null;
            _ = LoadSelectionAsync();
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (request == activeRequest && IsAccessDenied(error))
            {
                ShowAccessDenied(error);
            }
            else if (request == activeRequest && !refreshPending && (showProgress || !hasLoaded))
            {
                ShowStatus(CastarServerClient.DescribeError(error));
            }
        }
        finally
        {
            if (request == activeRequest)
            {
                activeRequest = null;
                if (refreshPending)
                {
                    _ = RefreshAsync(showProgress);
                }
                else
                {
                    Progress.IsLoading = false;
                }
            }
        }
    }

    private async Task<PurchaseRow[]> ConvertPurchasesAsync(PurchaseDto[] rows, string target, CancellationToken token)
    {
        var rateKeys = rows.SelectMany(PurchaseRow.RateKeys);
        var rates = await exchangeRates.GetAsync(rateKeys, target, token);
        token.ThrowIfCancellationRequested();
        return rows.Select(row => new PurchaseRow(row, target, rates, null)).ToArray();
    }

    private async Task RefreshComparisonAsync(PurchaseRow[] rows, RangeDate range, string target)
    {
        comparisonRequest?.Cancel();
        using var request = new CancellationTokenSource();
        comparisonRequest = request;
        comparison.IsComparisonLoading = true;
        try
        {
            if (!HistoricalExchangeRates.IsCurrencyCode(target) || rows.Any(row => row.AmountWarning is not null))
            {
                comparison.SetComparison(null, target, "Для сравнения нужны валюта и курсы");
                return;
            }
            if (PeriodComparison.PreviousPeriod(range.StartDate, range.EndDate) is not { } previous)
            {
                comparison.SetComparison(null, target, "Нет предыдущего периода");
                return;
            }

            var summaries = await server.GetPurchaseSummariesAsync(previous.StartDate, previous.EndDate, request.Token);
            var previousRows = await ConvertPurchasesAsync(summaries, target, request.Token);
            if (request.IsCancellationRequested || comparisonRequest != request)
            {
                return;
            }

            if (previousRows.Any(row => row.AmountWarning is not null))
            {
                comparison.SetComparison(null, target, "Для предыдущего периода нет валюты или курса");
            }
            else
            {
                comparison.SetComparison(rows.Sum(row => row.DisplayTotal) - previousRows.Sum(row => row.DisplayTotal), target);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error) || error is OverflowException)
        {
            if (comparisonRequest == request && !request.IsCancellationRequested)
            {
                comparison.SetComparison(null, target, "Не удалось сравнить периоды");
            }
        }
        finally
        {
            if (comparisonRequest == request)
            {
                comparisonRequest = null;
                comparison.IsComparisonLoading = false;
            }
        }
    }

    private static string[] FormatPurchaseTotals(IEnumerable<PurchaseRow> rows) =>
        rows.SelectMany(row => row.SelectionAmounts())
            .Where(row => row.Amount.HasValue && HistoricalExchangeRates.IsCurrencyCode(row.Currency))
            .Select(row => (row.Amount!.Value, row.Currency)).ToMoneyGroups().ToArray();

    private void ShowPurchases(PurchaseRow[] rows, string target)
    {
        var totals = FormatPurchaseTotals(rows);
        ExpenseNativeTotals.ItemsSource = totals.Length > 1 ? totals : null;
        var excludedCount = rows.Count(row => row.AmountWarning is not null);
        ExpenseTotal.Text = totals.Length switch
        {
            1 => totals[0],
            0 when excludedCount > 0 => "Итог недоступен",
            _ => ""
        };
        ExpenseTotalWarning.ToolTip = excludedCount > 0
            ? $"Покупок вне итога за период: {excludedCount} из {rows.Length}."
            : null;
        UpdateEmptyPurchases();
        if (purchases.Count == rows.Length && purchases.Zip(rows).All(pair => pair.First.EquivalentTo(pair.Second)))
        {
            return;
        }

        var selectedIds = PurchasesList.SelectedItems.OfType<PurchaseRow>().Select(row => row.Id).ToHashSet();
        var current = purchases.ToDictionary(row => row.Id);
        var receivedIds = rows.Select(row => row.Id).ToHashSet();
        applyingPurchases = true;
        try
        {
            for (var index = purchases.Count - 1; index >= 0; index--)
            {
                if (!receivedIds.Contains(purchases[index].Id))
                {
                    purchases.RemoveAt(index);
                }
            }

            for (var index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                if (!current.TryGetValue(row.Id, out var previous))
                {
                    purchases.Insert(index, row);
                    continue;
                }

                if (!ReferenceEquals(purchases[index], previous))
                {
                    purchases.Move(purchases.IndexOf(previous), index);
                }

                if (previous.EquivalentTo(row))
                {
                    continue;
                }

                if (previous.Source.UserId == row.Source.UserId && row.Source.Owner?.HasAvatar == true)
                {
                    row.SetOwnerAvatar(previous.OwnerAvatar);
                }

                purchases[index] = row;
            }

            if (selectedIds.Count > 0)
            {
                foreach (var row in PurchasesList.Items.OfType<PurchaseRow>().Where(row => selectedIds.Contains(row.Id)))
                {
                    if (!PurchasesList.SelectedItems.Contains(row))
                    {
                        PurchasesList.SelectedItems.Add(row);
                    }
                }
            }
        }
        finally
        {
            applyingPurchases = false;
            UpdatePurchaseDaySeparators();
            UpdatePurchaseSelection();
            UpdateEmptyPurchases();
        }
    }

    private void ShowStatus(string status)
    {
        StatusText.Text = status;
        StatusText.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateEmptyPurchases();
    }

    private static bool IsAccessDenied(Exception error) =>
        error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };

    private void ShowAccessDenied(Exception error)
    {
        dataStale = true;
        CancelRefresh();
        ClearPurchases();
        ShowStatus(CastarServerClient.DescribeError(error));
    }

    internal void RevealNotification(Guid id, DateTime? addedOn)
    {
        SetUncategorizedFilter(false);
        notificationTarget = id;
        if (!Dates.IncludeOperationDate(addedOn) && !SelectNotificationTarget())
        {
            _ = RefreshAfterServerChangeAsync();
        }
    }

    private bool SelectNotificationTarget()
    {
        if (notificationTarget is not { } id || purchases.FirstOrDefault(row => row.Id == id) is not { } selected)
        {
            return false;
        }

        notificationTarget = null;
        PurchaseSearchBox.Clear();
        PurchasesList.SelectedItem = selected;
        PurchasesList.ScrollIntoView(selected);
        return true;
    }
}
