using Castar.Compontents;
using Castar.ServerConnection;
using Castar.Settings;
using Castar.Statistics;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Castar.Contents;

public partial class StatisticsContent : UserControl
{
    private readonly BudgetStatistics statistics;
    private readonly ClientSettings settings;
    private readonly CastarServerClient server;
    private bool listeningForChanges;
    private bool dataStale = true;
    private CancellationTokenSource? activeRequest;
    private Task? scheduledRefresh;
    private TaskCompletionSource? refreshCompletion;
    private int dataVersion;
    private int refreshGeneration;
    private StatisticsSnapshot? snapshot;
    private string[] currencyCodes = [];
    private string? preferredCurrency;
    private bool updatingCurrencyPicker;
    private Task<StatisticsSnapshot>? periodTask;
    internal event Action<DateOnly>? ExpenseDayRequested;
    internal event Action<string>? UncategorizedRequested;
    private SelectorRangeDates? periodSelector;
    private bool periodChanged;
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
        periodChanged = true;
    }

    internal StatisticsContent(BudgetStatistics statistics, CastarServerClient server, ClientSettings settings)
    {
        this.statistics = statistics;
        this.settings = settings;
        this.server = server;
        InitializeComponent();
        BurnHistoryPicker.ItemsSource = BurnHistoryPeriods;
        BurnHistoryPicker.SelectedValue = burnHistoryMonths;
        remainingChart = CreateChart("Динамика остатка средств");
        monthlyChart = CreateChart("Доходы и расходы по месяцам", true);
        burnChart = CreateChart("Скорость расходования бюджета", true);
        burnChart.UpdateStarted += chart => updateBurnStroke?.Invoke(chart.CoreChart);
        HeatPanel.Plot.Height = double.NaN;
        CategoriesPanel.KindChanged += (_, _) => DrawCategoryChart();
        CategoriesPanel.FilterChanged += (_, _) => SaveCategoryChartFilter();
        server.ConnectionChanged += async (_, _) =>
        {
            CancelUncategorized();
            uncategorizedPeriod = null;
            uncategorizedStale = true;
            statistics.InvalidateCache();
            InvalidateCurrentBalance();
            await ResetAsync();
        };
        settings.PropertyChanged += Settings_PropertyChanged;
    }

    private StatisticsChartCard[] Cards => [RemainingPanel, BurnPanel, MonthlyPanel, HeatPanel];
    private async void Statistics_Loaded(object sender, RoutedEventArgs e) => await StartAsync();
    private void Statistics_Unloaded(object sender, RoutedEventArgs e) => Stop();
    private async void Statistics_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded && IsVisible)
        {
            await StartAsync();
        }
        else
        {
            Stop();
        }
    }
    private async Task StartAsync()
    {
        if (!IsVisible || listeningForChanges || periodSelector is null)
        {
            return;
        }

        listeningForChanges = true;
        _ = EnsureUncategorizedAsync();
        if (periodChanged)
        {
            periodChanged = false;
            await ResetAsync();
        }
        else
        {
            var now = DateTimeOffset.UtcNow;
            if (RatesExpired(categoryChartSnapshot?.RatesValidUntil, now))
            {
                categoryChartStale = true;
            }

            EnsureCategoryChart();
            if (dataStale || RatesExpired(snapshot?.RatesValidUntil, now) || RatesExpired(remainingSnapshot?.RatesValidUntil, now)
                || RatesExpired(burnSnapshot?.RatesValidUntil, now) || RatesExpired(baselineSnapshot?.RatesValidUntil, now))
            {
                await RefreshAsync();
            }
            else
            {
                await EnsureCurrentBalanceAsync();
            }
        }
    }

    private static bool RatesExpired(DateTimeOffset? validUntil, DateTimeOffset now) => validUntil is { } expiry && now >= expiry;
    private void Stop()
    {
        listeningForChanges = false;
        if (burnRequest is not null)
        {
            dataStale = true;
        }

        if (currentBalanceRequest is not null)
        {
            InvalidateCurrentBalance();
        }

        CancelRefresh();
        CancelUncategorized();
        CancelCategoryChart(clear: false);
        foreach (var card in Cards)
        {
            card.Stop();
        }
    }
    private void BudgetContent_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Totals is not null)
        {
            Totals.Tag = e.NewSize.Width >= 1100 ? 6 : 3;
        }
    }

    private async void Dates_DateRangeChanged(object? sender, EventArgs e)
    {
        dataStale = true;
        if (!listeningForChanges)
        {
            periodChanged = true;
            return;
        }
        periodChanged = false;
        await ResetAsync();
    }
    private async void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ClientSettings.DisplayCurrency) or nameof(ClientSettings.DisplayTimeZoneId))
        {
            statistics.InvalidateCache();
            InvalidateCurrentBalance();
            await ResetAsync();
        }
    }
    private Task ResetAsync(bool reload = true)
    {
        if (periodSelector is not { HasCompleteRange: true })
        {
            CancelUncategorized();
            uncategorizedPeriod = null;
            uncategorizedStatus.Update(false, false, message: "Укажите период.");
        }
        else if (reload)
        {
            _ = EnsureUncategorizedAsync();
        }

        CancelRefresh();
        CancelCategoryChart(clear: true);
        if (periodSelector is { HasCompleteRange: false } && currentBalanceRequest is not null)
        {
            InvalidateCurrentBalance();
        }

        dataStale = true;
        periodTask = null;
        snapshot = remainingSnapshot = baselineSnapshot = null;
        renderedRemaining = renderedMonthly = null;
        renderedBurnKey = null;
        DrawPeriodTotals();
        foreach (var card in Cards)
        {
            card.Reset();
        }

        if (!reload)
        {
            return Task.CompletedTask;
        }

        EnsureCategoryChart();
        return listeningForChanges ? RefreshAsync() : Task.CompletedTask;
    }
    private void CancelRefresh()
    {
        refreshGeneration++;
        scheduledRefresh = null;
        var old = activeRequest;
        activeRequest = null;
        old?.Cancel();
        burnRequest?.Cancel();
    }

    internal Task RefreshAfterServerChangeAsync()
    {
        RefreshCategoryChartAfterServerChange();
        InvalidateCurrentBalance();
        dataStale = true;
        dataVersion++;
        if (!listeningForChanges)
        {
            return Task.CompletedTask;
        }

        if (scheduledRefresh is not null)
        {
            return scheduledRefresh;
        }

        var generation = refreshGeneration;
        scheduledRefresh = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                while (listeningForChanges && generation == refreshGeneration)
                {
                    // A financial event invalidates the result, not the running HTTP request.
                    // Let independent cards finish, then merge every pending event into one reload.
                    if (refreshCompletion is { } running)
                    {
                        await running.Task;
                    }

                    if (!listeningForChanges || generation != refreshGeneration)
                    {
                        return;
                    }

                    var version = dataVersion;
                    await RefreshAsync();
                    if (version == dataVersion)
                    {
                        return;
                    }
                }
            }
            finally
            {
                if (generation == refreshGeneration)
                {
                    scheduledRefresh = null;
                }
            }
        }, DispatcherPriority.Background).Task.Unwrap();
        return scheduledRefresh;
    }

    internal Task RefreshAfterCacheClearAsync(bool reload = true)
    {
        InvalidateCurrentBalance();
        return ResetAsync(reload);
    }
    private async Task RefreshAsync()
    {
        if (!Dates.HasCompleteRange)
        {
            return;
        }

        if (activeRequest is not null && refreshCompletion is { } running)
        {
            await running.Task;
            return;
        }
        var currentBalance = EnsureCurrentBalanceAsync();
        var range = Dates.RangeDate;
        if (range.StartDate > range.EndDate)
        {
            foreach (var card in Cards)
            {
                card.Message("Дата начала позже даты окончания.");
            }

            await currentBalance;
            return;
        }
        using var request = new CancellationTokenSource();
        activeRequest = request;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        refreshCompletion = completion;
        var version = dataVersion;
        dataStale = true;
        UpdateBurnMonths();
        var currency = settings.DisplayCurrency;
        periodTask = LoadPeriodAsync(range, currency, request.Token);
        var remainingTask = statistics.LoadAsync(range.StartDate, range.EndDate, currency, request.Token);
        var period = periodTask;
        var tasks = new[]
        {
            MonthlyPanel.LoadAsync(period, _ => DrawMonthly(), request.Token),
            HeatPanel.LoadAsync(period, _ => DrawHeatmap(), request.Token),
            RemainingPanel.LoadAsync(remainingTask, result => { remainingSnapshot = result; UpdateCurrencyPicker(); DrawRemainingSelected(); }, request.Token),
            LoadBurnAsync(period, request.Token),
            currentBalance
        };
        try
        {
            await Task.WhenAll(tasks);
            if (activeRequest == request)
            {
                dataStale = version != dataVersion || currentBalanceError is not null || Cards.Any(card => !card.LastLoadSucceeded);
            }
        }
        finally
        {
            if (activeRequest == request)
            {
                activeRequest = null;
            }
            if (refreshCompletion == completion)
            {
                refreshCompletion = null;
            }

            completion.TrySetResult();
        }
    }
    private async Task<StatisticsSnapshot> LoadPeriodAsync(RangeDate range, string currency, CancellationToken token)
    {
        var result = await statistics.LoadPeriodAsync(range.StartDate, range.EndDate, currency, token);
        token.ThrowIfCancellationRequested();
        snapshot = result;
        UpdateCurrencyPicker();
        DrawPeriodTotals();
        return result;
    }

    private void UpdateCurrencyPicker()
    {
        var codes = (snapshot?.Currencies ?? []).Concat(remainingSnapshot?.Currencies ?? [])
            .Concat(currentBalanceSnapshot?.Currencies ?? []).Select(row => row.Currency)
            .Concat(currentBalanceSnapshot is not null && settings.DisplayCurrency.Length > 0
                ? new[] { settings.DisplayCurrency } : Array.Empty<string>()).Distinct().Order().ToArray();
        var previous = CurrencyPicker.SelectedItem as string;
        updatingCurrencyPicker = true;
        if (!codes.SequenceEqual(currencyCodes))
        {
            currencyCodes = codes;
            CurrencyPicker.ItemsSource = codes;
        }
        var currency = codes.Contains(preferredCurrency) ? preferredCurrency : codes.FirstOrDefault();
        if (!Equals(CurrencyPicker.SelectedItem, currency))
        {
            CurrencyPicker.SelectedItem = currency;
        }

        CurrencyPicker.Visibility = codes.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        updatingCurrencyPicker = false;
        if (previous != currency)
        {
            renderedRemaining = null;
            DrawTotals();
            DrawMonthly();
            DrawHeatmap();
            DrawBurn();
            DrawRemainingSelected();
            DrawCategoryChart();
        }
    }
    private string? SelectedCurrency => CurrencyPicker.SelectedItem as string;
    private StatisticsCurrency? PeriodCurrency => snapshot?.Currencies.FirstOrDefault(row => row.Currency == SelectedCurrency);
    private void CurrencyPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingCurrencyPicker)
        {
            return;
        }

        preferredCurrency = SelectedCurrency;
        renderedRemaining = null;
        DrawTotals();
        DrawMonthly();
        DrawHeatmap();
        DrawRemainingSelected();
        DrawBurn();
        DrawCategoryChart();
    }
}
