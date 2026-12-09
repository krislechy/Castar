using Castar.Extensions;
using Castar.Api;
using Castar.Compontents;
using Castar.Currency;
using Castar.Models.DataBase;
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
using System.Windows.Threading;

namespace Castar.Contents;

public partial class IncomesContent : UserControl
{
    private readonly CastarServerClient server;
    private readonly ClientSettings settings;
    private readonly HistoricalExchangeRates exchangeRates;
    private readonly PeriodClassification classification;
    private readonly IncomesViewModel context = new();
    private bool listeningForChanges;
    private CancellationTokenSource? activeRequest;
    private CancellationTokenSource? comparisonRequest;
    private bool refreshPending;
    private bool dataStale = true;
    private (DateTime Start, DateTime Finish, string Currency, string TimeZone)? renderedQuery;
    private Guid? notificationTarget;
    private IReadOnlyDictionary<Guid, BudgetCategoryDto>? categoryNames;
    private bool applyingIncomes;
    private long revealGeneration;
    private long incomeConnectionRevision;
    private SelectorRangeDates? periodSelector;
    internal SelectorRangeDates SelectorRangeDatesElement => periodSelector
        ?? throw new InvalidOperationException("Период рабочего пространства ещё не подключён.");
    private RangeDate Range => SelectorRangeDatesElement.RangeDate;

    internal void BindPeriodSelector(SelectorRangeDates selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (ReferenceEquals(periodSelector, selector))
        {
            return;
        }

        if (periodSelector is not null)
        {
            periodSelector.DateRangeChanged -= SelectorRangeDates_DateRangeChanged;
        }

        periodSelector = selector;
        selector.DateRangeChanged += SelectorRangeDates_DateRangeChanged;
        dataStale = true;
    }

    public IncomesContent(CastarServerClient server, ClientSettings settings, HistoricalExchangeRates exchangeRates,
        ExpenseCategorizationService? categorization = null)
    {
        this.server = server;
        this.settings = settings;
        this.exchangeRates = exchangeRates;
        context.SummaryCurrency = settings.DisplayCurrency;
        DataContext = context;
        InitializeComponent();
        classification = new(ClassificationButton, server, settings, categorization, BudgetEvents.Income, "Доходы");
        SelectionAmount.EnableSelectAll(IncomesListView);
        server.ConnectionChanged += Server_ConnectionChanged;
        settings.PropertyChanged += Settings_PropertyChanged;
        IsVisibleChanged += Incomes_IsVisibleChanged;
    }

    private async void Incomes_Loaded(object sender, RoutedEventArgs e) => await StartListeningAsync();

    private void Incomes_Unloaded(object sender, RoutedEventArgs e) => StopListening();

    private async void Incomes_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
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
        if (dataStale)
        {
            await RefreshAsync();
        }
        else
        {
            classification.Refresh(Range.StartDate, Range.EndDate, force: false);
        }
    }

    private void StopListening()
    {
        if (comparisonRequest is not null)
        {
            dataStale = true;
        }

        revealGeneration++;
        listeningForChanges = false;
        CancelRefresh();
        context.IsLoading = false;
    }

    private async void Server_ConnectionChanged(object? sender, EventArgs e)
    {
        classification.Clear();
        InvalidateCategoryNames();
        incomeConnectionRevision++;
        notificationTarget = null;
        expandedGroups.Clear();
        CancelRefresh();
        dataStale = true;
        renderedQuery = null;
        context.Incomes = [];
        context.HasLoaded = false;
        context.Status = "";
        context.SetComparison(null, settings.DisplayCurrency);
        if (listeningForChanges)
        {
            await RefreshAsync();
        }
    }

    private async void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(ClientSettings.DisplayCurrency) or nameof(ClientSettings.DisplayTimeZoneId)))
        {
            return;
        }

        dataStale = true;
        if (listeningForChanges)
        {
            await RefreshAsync();
        }
    }

    private void CancelRefresh()
    {
        comparisonRequest?.Cancel();
        refreshPending = false;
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

    internal void InvalidateCategoryNames() => categoryNames = null;

    private Task RefreshAsync() => RefreshAsync(Range.StartDate, Range.EndDate);

    private async Task RefreshAsync(DateTime start, DateTime finish)
    {
        CancelRefresh();
        dataStale = true;
        if (!SelectorRangeDatesElement.HasCompleteRange)
        {
            classification.Clear();
            renderedQuery = null;
            UpdateRows([]);
            context.HasLoaded = false;
            context.IsLoading = false;
            context.Status = "";
            context.SetComparison(null, settings.DisplayCurrency);
            return;
        }
        if (start > finish)
        {
            context.Status = "Дата начала позже даты окончания.";
            context.IsLoading = false;
            return;
        }
        classification.Refresh(start, finish);
        using var request = new CancellationTokenSource();
        activeRequest = request;
        var target = settings.DisplayCurrency;
        var query = (start, finish, target, settings.DisplayTimeZoneId);
        context.IsLoading = renderedQuery != query;
        context.SummaryCurrency = target;
        if (renderedQuery != query)
        {
            context.HasLoaded = false;
            context.SetComparison(null, target);
        }
        try
        {
            var previousAvatars = context.Incomes.Select(row => row.Income.User)
                .Where(user => user.ImageRaw is { Length: > 0 }).DistinctBy(user => user.Id)
                .ToDictionary(user => user.Id, user => user.ImageRaw!);
            var incomes = await server.GetIncomesAsync(start, finish, previousAvatars, request.Token);
            if (request != activeRequest || refreshPending)
            {
                return;
            }

            var rates = await exchangeRates.GetAsync(incomes.Select(income =>
                (income.Currency, income.RateDate ?? BudgetTime.BelgradeDate(income.AddedOn))), target, request.Token);
            if (request != activeRequest || refreshPending)
            {
                return;
            }

            if (categoryNames is null && incomes.Any(income => income.CategoryId.HasValue))
            {
                var categories = await server.GetOperationCategoriesAsync(BudgetEvents.Income, request.Token);
                if (request != activeRequest || refreshPending)
                {
                    return;
                }

                categoryNames = categories?.ToDictionary(category => category.Id);
            }
            var rows = incomes.Select(income => CreateRow(income, target, rates) with
            {
                Category = income.CategoryId is { } categoryId
                    ? new IncomeCategoryGroup(categoryId, categoryNames?.GetValueOrDefault(categoryId))
                    : IncomeCategoryGroup.Uncategorized
            }).ToArray();
            dataStale = false;
            renderedQuery = query;
            UpdateRows(rows);
            context.HasLoaded = true;
            SelectNotificationTarget();
            notificationTarget = null;
            var currencyStatus = rows.Any(row => !HistoricalExchangeRates.IsCurrencyCode(row.Income.Currency))
                ? "У части доходов не указана валюта." : "";
            var rateStatus = rows.Any(row => row.AggregateAmount is null && HistoricalExchangeRates.IsCurrencyCode(row.Income.Currency))
                ? "Для части доходов нет курса." : "";
            context.Status = string.Join(' ', new[] { currencyStatus, rateStatus }.Where(status => status.Length > 0));
            _ = RefreshComparisonAsync(rows, start, finish, target);
        }
        catch (Exception error) when (CastarServerClient.IsConnectionError(error))
        {
            if (request == activeRequest && !refreshPending)
            {
                if (error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                {
                    renderedQuery = null;
                    context.Incomes = [];
                    context.HasLoaded = false;
                }
                if (renderedQuery != query)
                {
                    context.Status = CastarServerClient.DescribeError(error);
                }
            }
        }
        finally
        {
            if (request == activeRequest)
            {
                activeRequest = null;
                if (refreshPending)
                {
                    _ = RefreshAsync();
                }
                else
                {
                    context.IsLoading = false;
                }
            }
        }
    }

    private async Task RefreshComparisonAsync(IncomeDisplayRow[] rows, DateTime start, DateTime finish, string target)
    {
        comparisonRequest?.Cancel();
        using var request = new CancellationTokenSource();
        comparisonRequest = request;
        context.IsComparisonLoading = true;
        try
        {
            if (!HistoricalExchangeRates.IsCurrencyCode(target) || rows.Any(row => row.AggregateAmount is null))
            {
                context.SetComparison(null, target, "Для сравнения нужны валюта и курсы");
                return;
            }
            if (PeriodComparison.PreviousPeriod(start, finish) is not { } previous)
            {
                context.SetComparison(null, target, "Нет предыдущего периода");
                return;
            }

            // Reuse the same HTTP, date/time and historical FX pipeline as the visible period.
            // The comparison loads independently and never delays the list or its current total.
            var incomes = await server.GetIncomeAmountsAsync(previous.StartDate, previous.EndDate, request.Token);
            var rates = await exchangeRates.GetAsync(incomes.Select(income =>
                (income.Currency, income.RateDate ?? BudgetTime.BelgradeDate(income.AddedOn))), target, request.Token);
            if (request.IsCancellationRequested || comparisonRequest != request)
            {
                return;
            }

            var previousRows = incomes.Select(income => CreateRow(income, target, rates)).ToArray();
            if (previousRows.Any(row => row.AggregateAmount is null))
            {
                context.SetComparison(null, target, "Для предыдущего периода нет валюты или курса");
            }
            else
            {
                context.SetComparison(rows.Sum(row => row.AggregateAmount!.Value) -
                    previousRows.Sum(row => row.AggregateAmount!.Value), target);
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
                context.SetComparison(null, target, "Не удалось сравнить периоды");
            }
        }
        finally
        {
            if (comparisonRequest == request)
            {
                comparisonRequest = null;
                context.IsComparisonLoading = false;
            }
        }
    }

    private IncomeDisplayRow CreateRow(Income income, string target,
        IReadOnlyDictionary<(string Currency, DateOnly Date), decimal> rates)
    {
        var displayDate = BudgetTime.InZone(income.AddedOn, settings.DisplayTimeZone);
        if (HistoricalExchangeRates.IsCurrencyCode(income.Currency))
        {
            if (target.Length == 0 || income.Currency == target)
            {
                return new(income, MoneyAmountDisplay.Create(income.Sum, income.Currency), income.Sum, income.Currency, displayDate);
            }

            if (rates.TryGetValue((income.Currency!, income.RateDate ?? BudgetTime.BelgradeDate(income.AddedOn)), out var rate))
            {
                var converted = HistoricalExchangeRates.ConvertAmount(income.Sum, rate);
                return new(income, MoneyAmountDisplay.Create(income.Sum, income.Currency, converted, target), converted, target, displayDate);
            }
        }

        return new(income, MoneyAmountDisplay.Create(income.Sum, income.Currency), null, null, displayDate);
    }

    private void UpdateRows(IncomeDisplayRow[] rows)
    {
        var previous = context.Incomes;
        if (previous.Count == rows.Length && previous.Zip(rows).All(pair => SameRow(pair.First, pair.Second)))
        {
            return;
        }

        var selectedIds = IncomesListView.SelectedItems.Cast<IncomeDisplayRow>().Select(row => row.Income.Id).ToHashSet();
        applyingIncomes = true;
        try
        {
            if (previous is ObservableCollection<IncomeDisplayRow> current && current.Count == rows.Length
                && current.Zip(rows).All(pair => pair.First.Income.Id == pair.Second.Income.Id))
            {
                for (var index = 0; index < rows.Length; index++)
                {
                    if (!SameRow(current[index], rows[index]))
                    {
                        current[index] = rows[index];
                    }
                }

                context.OnPropertyChanged(nameof(IncomesViewModel.TotalSum));
            }
            else
            {
                context.Incomes = new ObservableCollection<IncomeDisplayRow>(rows);
            }

            if (selectedIds.Count > 0)
            {
                foreach (var row in IncomesListView.Items.OfType<IncomeDisplayRow>().Where(row => selectedIds.Contains(row.Income.Id)))
                {
                    if (!IncomesListView.SelectedItems.Contains(row))
                    {
                        IncomesListView.SelectedItems.Add(row);
                    }
                }
            }
        }
        finally
        {
            applyingIncomes = false;
            UpdateIncomeSelection();
        }
    }

    internal void RevealNotification(Guid id, DateTime? addedOn)
    {
        SetUncategorizedFilter(false);
        notificationTarget = id;
        if (!SelectorRangeDatesElement.IncludeOperationDate(addedOn) && !SelectNotificationTarget())
        {
            _ = RefreshAfterServerChangeAsync();
        }
    }

    private bool SelectNotificationTarget()
    {
        if (notificationTarget is not { } id || context.Incomes.FirstOrDefault(row => row.Income.Id == id) is not { } selected)
        {
            return false;
        }

        notificationTarget = null;
        IncomeSearchBox.Clear();
        expandedGroups.Add(selected.Category.Id);
        IncomesListView.UpdateLayout();
        foreach (var expander in IncomesListView.GetVisualDescendants<Expander>())
        {
            if (expander.DataContext is CollectionViewGroup { Name: IncomeCategoryGroup group } && group.Id == selected.Category.Id)
            {
                expander.IsExpanded = true;
            }
        }

        IncomesListView.SelectedItem = null;
        IncomesListView.SelectedItem = selected;
        IncomesListView.ScrollIntoView(selected);
        var reveal = ++revealGeneration;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => RevealLoadedIncome(selected, reveal)));
        return true;
    }

    private void RevealLoadedIncome(IncomeDisplayRow selected, long generation)
    {
        if (generation != revealGeneration || !listeningForChanges || !IsVisible ||
            IncomesListView.SelectedItem is not IncomeDisplayRow current || current.Income.Id != selected.Income.Id)
        {
            return;
        }

        var index = IncomesListView.Items.IndexOf(current);
        if (index < 0)
        {
            return;
        }

        IncomesListView.GetVisualDescendants<VirtualizingStackPanel>().FirstOrDefault()?.BringIndexIntoViewPublic(index);
        IncomesListView.UpdateLayout();
        foreach (var expander in IncomesListView.GetVisualDescendants<Expander>())
        {
            if (expander.DataContext is CollectionViewGroup { Name: IncomeCategoryGroup group } && group.Id == current.Category.Id)
            {
                expander.IsExpanded = true;
            }
        }

        IncomesListView.UpdateLayout();
        IncomesListView.ScrollIntoView(current);
        (IncomesListView.ItemContainerGenerator.ContainerFromItem(current) as FrameworkElement)?.BringIntoView();
    }

    private static bool SameRow(IncomeDisplayRow previous, IncomeDisplayRow next)
    {
        var first = previous.Income;
        var second = next.Income;
        return first.Id == second.Id && first.Sum == second.Sum && first.Currency == second.Currency
            && previous.Category == next.Category && first.CategoryState == second.CategoryState
            && first.AddedOn == second.AddedOn && first.Source == second.Source && first.UserId == second.UserId
            && first.User.Name == second.User.Name && first.User.Sex == second.User.Sex
            && first.User.ColorRaw.AsSpan().SequenceEqual(second.User.ColorRaw)
            && first.User.ImageRaw.AsSpan().SequenceEqual(second.User.ImageRaw)
            && previous.Amount == next.Amount && previous.DisplayDate == next.DisplayDate
            && previous.AggregateAmount == next.AggregateAmount && previous.AggregateCurrency == next.AggregateCurrency;
    }

    private async void SelectorRangeDates_DateRangeChanged(object? sender, EventArgs e)
    {
        dataStale = true;
        if (!SelectorRangeDatesElement.HasCompleteRange && !listeningForChanges)
        {
            classification.Clear();
        }

        if (listeningForChanges && e is RangeDate range)
        {
            await RefreshAsync(range.StartDate, range.EndDate);
        }
    }
}
