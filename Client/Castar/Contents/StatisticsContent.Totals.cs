using Castar.Extensions;
using Castar.Currency;
using Castar.ServerConnection;
using Castar.Statistics;
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Castar.Contents;

public partial class StatisticsContent
{
    private StatisticsSnapshot? currentBalanceSnapshot;
    private DateOnly? currentBalanceDate;
    private Task? currentBalanceTask;
    private CancellationTokenSource? currentBalanceRequest;
    private int currentBalanceVersion;
    private string? currentBalanceError;
    private int reserveHistoryMonths = 3;

    public string ReserveHistorySelection => reserveHistoryMonths.ToString(CultureInfo.InvariantCulture);

    private void InvalidateCurrentBalance()
    {
        currentBalanceVersion++;
        currentBalanceRequest?.Cancel();
        currentBalanceRequest = null;
        currentBalanceTask = null;
        currentBalanceSnapshot = null;
        currentBalanceError = null;
    }

    private Task EnsureCurrentBalanceAsync()
    {
        if (!Dates.HasCompleteRange)
        {
            return Task.CompletedTask;
        }

        var asOf = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(asOf, settings.DisplayTimeZone).DateTime);
        if (currentBalanceDate != today || (currentBalanceSnapshot?.NextOperationUtc is { } next && asOf >= next)
            || RatesExpired(currentBalanceSnapshot?.RatesValidUntil, asOf))
        {
            InvalidateCurrentBalance();
            currentBalanceDate = today;
        }
        if (currentBalanceTask is { } previous && (!previous.IsCompleted || currentBalanceSnapshot is not null && currentBalanceError is null))
        {
            return previous;
        }

        currentBalanceError = null;
        var request = new CancellationTokenSource();
        currentBalanceRequest = request;
        DrawTotals();
        return currentBalanceTask = LoadCurrentBalanceAsync(asOf, request, currentBalanceVersion);
    }

    private async Task LoadCurrentBalanceAsync(DateTimeOffset asOf, CancellationTokenSource request, int version)
    {
        try
        {
            var result = await statistics.LoadCurrentAsync(asOf, settings.DisplayTimeZone,
                settings.DisplayCurrency, request.Token);
            if (version != currentBalanceVersion || request.IsCancellationRequested)
            {
                return;
            }

            currentBalanceSnapshot = result;
            currentBalanceError = null;
            UpdateCurrencyPicker();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        catch (StatisticsCacheInvalidatedException)
        {
            return;
        }
        catch (Exception error)
        {
            if (version == currentBalanceVersion)
            {
                currentBalanceError = CastarServerClient.IsConnectionError(error)
                    ? CastarServerClient.DescribeError(error) : "Не удалось загрузить текущий остаток.";
            }
        }
        finally
        {
            if (currentBalanceRequest == request)
            {
                currentBalanceRequest = null;
            }

            request.Dispose();
            if (version == currentBalanceVersion)
            {
                DrawTotals();
            }
        }
    }

    private void DrawTotals() => DrawTotals(reserveOnly: false);

    private void DrawTotals(bool reserveOnly)
    {
        var period = PeriodCurrency;
        var code = SelectedCurrency ?? settings.DisplayCurrency;
        var current = currentBalanceSnapshot?.Currencies.FirstOrDefault(row => row.Currency == code);
        var amount = current?.RemainingPoints.LastOrDefault()?.Amount;
        var warning = currentBalanceError ?? current?.RemainingWarning ?? "";
        if (currentBalanceSnapshot is { } complete && current is null)
        {
            if (!complete.HasRecords || complete.Currencies.Count > 0
                && complete.Currencies.All(row => row.RemainingWarning.Length == 0)
                && complete.UnconvertedIncomes + complete.UnconvertedExpenses == 0)
            {
                amount = 0m;
            }
            else
            {
                warning = complete.Currencies.Select(row => row.RemainingWarning).FirstOrDefault(text => text.Length > 0)
                    ?? "Начальный остаток недоступен: в истории отсутствует валюта или курс.";
            }
        }
        var reserve = FinancialReserve(current, amount, code);
        if (reserveOnly && Totals.Items.OfType<StatisticsTotal>().FirstOrDefault(row => row.HasReserveSelector) is { } existing)
        {
            existing.UpdateReserve(reserve);
            return;
        }

        Dashboard.Visibility = Visibility.Visible;
        Totals.ItemsSource = new[]
        {
            FormatTotal("Доходы", period?.Income, period?.Currency ?? code),
            FormatTotal("Расходы", period?.Expenses, period?.Currency ?? code),
            FormatTotal("Итог за период", period?.Balance, period?.Currency ?? code) with
            {
                Sign = Math.Sign(period?.Balance ?? 0m)
            },
            new StatisticsTotal("Текущий остаток", amount is { } balance
                ? balance.ToRoundedMoneyText(code)
                : "—", warning, currentBalanceRequest is not null),
            reserve,
            new StatisticsTotal("Категории", "") { CategoryStatus = uncategorizedStatus }
        };
    }

    private void ReserveHistory_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { DataContext: StatisticsTotal { HasReserveSelector: true }, SelectedValue: string value }
            || !int.TryParse(value, CultureInfo.InvariantCulture, out var months)
            || months is not (3 or 6 or BudgetStatistics.MaxReserveHistoryMonths)
            || reserveHistoryMonths == months)
        {
            return;
        }

        reserveHistoryMonths = months;
        DrawTotals(reserveOnly: true);
    }

    private StatisticsTotal FinancialReserve(StatisticsCurrency? current, decimal? balance, string currency)
    {
        var tile = new StatisticsTotal("Финансовая подушка", "—", currentBalanceError ?? "",
            currentBalanceRequest is not null)
        {
            HasReserveSelector = true
        };
        if (currentBalanceSnapshot is not { } data)
        {
            return tile;
        }

        if (!HistoricalExchangeRates.IsCurrencyCode(settings.DisplayCurrency))
        {
            return tile with
            {
                Warning = "Выберите валюту отображения."
            };
        }

        var today = currentBalanceDate!.Value;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var historyStart = monthStart.AddMonths(-reserveHistoryMonths);
        if (data.EarliestOperationDate is not { } earliest || earliest > historyStart)
        {
            return tile with
            {
                Warning = $"Недостаточно истории за {reserveHistoryMonths} полных месяцев."
            };
        }

        if (current?.RemainingPoints.LastOrDefault() is not { } last)
        {
            return tile with
            {
                Warning = $"Нет расходов за {reserveHistoryMonths} полных месяцев."
            };
        }

        var history = current.DailyPoints.Where(point => point.Date >= historyStart && point.Date < monthStart).ToArray();
        if (history.Any(point => point.Expenses is null))
        {
            return tile with
            {
                Warning = "Для расчёта не хватает валюты или курса расходов."
            };
        }

        var average = history.Sum(point => point.Expenses.GetValueOrDefault()) / reserveHistoryMonths;
        if (average <= 0)
        {
            return tile with
            {
                Warning = "Нет положительных среднемесячных расходов."
            };
        }

        tile = tile with
        {
            AverageMonthlyExpenses = average.ToRoundedMoneyText(currency)
        };
        if (balance is null)
        {
            return tile with
            {
                Warning = "Текущий остаток недоступен."
            };
        }

        var months = (double)Math.Max(balance.Value, 0m) / (double)average;
        var days = Math.Ceiling(months * history.Length / reserveHistoryMonths);
        return tile with
        {
            Amount = $"{months:N1} мес.",
            EstimatedDepletion = days <= DateOnly.MaxValue.DayNumber - last.Date.DayNumber
                ? last.Date.AddDays((int)days).ToString("dd.MM.yyyy", CultureInfo.CurrentCulture)
                : null
        };
    }

    private void DrawPeriodTotals()
    {
        DrawTotals();
        MissingAmounts.Visibility = snapshot is { } data && data.UnconvertedIncomes + data.UnconvertedExpenses > 0
            ? Visibility.Visible : Visibility.Collapsed;
        if (snapshot is { } result)
        {
            MissingAmounts.Text = $"Вне итогов из-за отсутствия валюты или курса — доходы ({result.UnconvertedIncomes}), расходы ({result.UnconvertedExpenses}).";
        }
    }

    private static StatisticsTotal FormatTotal(string label, decimal? amount, string currency) =>
        new(label, amount is { } value ? value.ToRoundedMoneyText(currency) : "Недоступно");
}
