using Castar.Statistics;
using LiveChartsCore;
using LiveChartsCore.Drawing;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;
using LiveChartsCore.SkiaSharpView.Painting.ImageFilters;
using LiveChartsCore.SkiaSharpView.WPF;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Castar.Contents;

public partial class StatisticsContent
{
    private readonly CartesianChart burnChart;
    private CancellationTokenSource? burnRequest;
    private StatisticsSnapshot? baselineSnapshot;
    private string? renderedBurnKey;
    private Action<Chart>? updateBurnStroke;
    private bool updatingBurnPicker;
    private MonthChoice? selectedBurnMonth;
    private static readonly KeyValuePair<int, string>[] BurnHistoryPeriods =
        [new(3, "3 месяца"), new(6, "6 месяцев"), new(12, "12 месяцев")];
    private int burnHistoryMonths = 3;
    private StatisticsSnapshot? burnSnapshot;

    private void UpdateBurnMonths()
    {
        var start = new DateOnly(Dates.RangeDate.StartDate.Year, Dates.RangeDate.StartDate.Month, 1);
        var last = new DateOnly(Dates.RangeDate.EndDate.Year, Dates.RangeDate.EndDate.Month, 1);
        var months = new List<MonthChoice>();
        for (var month = start; month <= last;)
        {
            months.Add(new MonthChoice(month));
            if (month.Year == 9999 && month.Month == 12)
            {
                break;
            }

            month = month.AddMonths(1);
        }
        updatingBurnPicker = true;
        var previous = selectedBurnMonth;
        BurnMonthPicker.ItemsSource = months;
        selectedBurnMonth = months.FirstOrDefault(month => month == previous) ?? months.LastOrDefault();
        BurnMonthPicker.SelectedItem = selectedBurnMonth;
        BurnMonthPicker.Visibility = months.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        updatingBurnPicker = false;
    }

    private async void BurnMonthPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingBurnPicker || periodTask is null || !listeningForChanges)
        {
            return;
        }

        selectedBurnMonth = BurnMonthPicker.SelectedItem as MonthChoice;
        await LoadBurnAsync(periodTask, activeRequest?.Token ?? CancellationToken.None);
    }

    private async void BurnHistoryPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BurnHistoryPicker.SelectedValue is not int months || months == burnHistoryMonths)
        {
            return;
        }

        burnHistoryMonths = months;
        if (periodTask is not null && listeningForChanges)
        {
            await LoadBurnAsync(periodTask, activeRequest?.Token ?? CancellationToken.None);
        }
    }

    private async Task LoadBurnAsync(Task<StatisticsSnapshot> period, CancellationToken token)
    {
        burnRequest?.Cancel();
        baselineSnapshot = null;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        burnRequest = request;
        var month = selectedBurnMonth?.Month;
        if (month is null)
        {
            burnRequest = null;
            return;
        }
        var historyMonths = burnHistoryMonths;
        if ((month.Value.Year - 1) * 12 + month.Value.Month <= historyMonths)
        {
            BurnPanel.Reset();
            renderedBurnKey = null;
            BurnPanel.Message("Недостаточно предыдущих месяцев.");
            burnRequest = null;
            return;
        }
        var start = month.Value.AddMonths(-historyMonths).ToDateTime(TimeOnly.MinValue);
        var finish = month.Value.ToDateTime(TimeOnly.MinValue).AddTicks(-1);
        var history = statistics.LoadPeriodAsync(start, finish, settings.DisplayCurrency, request.Token);
        var monthStart = month.Value.ToDateTime(TimeOnly.MinValue);
        var monthFinish = month.Value.AddDays(DateTime.DaysInMonth(month.Value.Year, month.Value.Month) - 1)
            .ToDateTime(TimeOnly.MaxValue);
        var currentMonth = Dates.RangeDate.StartDate.Date <= monthStart && Dates.RangeDate.EndDate.Date >= monthFinish.Date
            ? period : statistics.LoadPeriodAsync(monthStart, monthFinish, settings.DisplayCurrency, request.Token);
        try
        {
            await BurnPanel.LoadAsync(CombineAsync(), _ => DrawBurn(), request.Token);
        }
        finally
        {
            if (burnRequest == request)
            {
                burnRequest = null;
            }
        }
        async Task<bool> CombineAsync()
        {
            await Task.WhenAll(currentMonth, history);
            var current = await currentMonth;
            var previous = await history;
            request.Token.ThrowIfCancellationRequested();
            burnSnapshot = current;
            baselineSnapshot = previous;
            return true;
        }
    }

    private void DrawBurn()
    {
        var currency = burnSnapshot?.Currencies.FirstOrDefault(row => row.Currency == SelectedCurrency);
        var month = selectedBurnMonth?.Month;
        if (month is null || baselineSnapshot is null || SelectedCurrency is null)
        {
            return;
        }

        currency ??= new StatisticsCurrency(SelectedCurrency, 0, 0, 0)
        {
            DailyPoints = Enumerable.Range(1, DateTime.DaysInMonth(month.Value.Year, month.Value.Month))
                .Select(day => new StatisticsDailyPoint(new DateOnly(month.Value.Year, month.Value.Month, day), 0,
                    burnSnapshot?.UnconvertedExpenses > 0 ? null : 0)).ToArray()
        };
        var history = baselineSnapshot.Currencies.FirstOrDefault(row => row.Currency == currency.Currency);
        var selected = currency.DailyPoints.Where(point => point.Date.Year == month.Value.Year && point.Date.Month == month.Value.Month).ToArray();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, settings.DisplayTimeZone).DateTime);
        decimal? spent = 0;
        var actual = new decimal?[selected.Length];
        for (var index = 0; index < selected.Length; index++)
        {
            var point = selected[index];
            spent = spent.HasValue && point.Expenses.HasValue ? spent.Value + point.Expenses : null;
            actual[index] = point.Date > today ? null : spent;
        }

        var baseline = history is null && baselineSnapshot.UnconvertedExpenses > 0
            ? new decimal?[selected.Length]
            : BudgetStatistics.AverageAccumulatedExpenses(month.Value, burnHistoryMonths, history?.DailyPoints ?? []);
        var message = baseline.Any(amount => amount is null)
            ? "Для среднего не хватает валюты или курса."
            : "";
        if (message.Length == 0 && selected.Any(point => point.Date <= today && !point.Expenses.HasValue))
        {
            message = "Часть расходов недоступна.";
        }

        BurnPanel.Message(message);
        var key = $"{currency.Currency}/{month}/{burnHistoryMonths}/{string.Join("|", actual)}/{string.Join("|", baseline)}";
        if (key == renderedBurnKey)
        {
            return;
        }

        renderedBurnKey = key;
        Attach(BurnPanel, burnChart);
        burnChart.XAxes = [new Axis { Labels = selected.Select(point => point.Date.ToString("dd.MM")).ToArray(), MinStep = 1, LabelsPaint = Paint("Foreground.Gray") }];
        burnChart.YAxes = [AmountAxis()];
        var historyLabel = BurnHistoryPeriods.First(option => option.Key == burnHistoryMonths).Value;
        var expected = DrawLine($"Среднее за {historyLabel}", "Foreground.Gray", baseline, currency.Currency);
        expected.Stroke = new SolidColorPaint(((SolidColorPaint)expected.Stroke!).Color, 2) { PathEffect = new DashEffect([5, 5]) };
        burnChart.Series = [DrawActualExpenses(actual, baseline, currency.Currency), expected];
    }

    private LineSeries<decimal?> DrawActualExpenses(decimal?[] actual, decimal?[] baseline, string currency)
    {
        var accent = Paint("Highlight").Color;
        var blue = new SKColor(87, 134, 255);
        var series = DrawLine("Расходы", "Highlight", actual, currency);
        series.Fill = new LinearGradientPaint(
            [accent.WithAlpha(32), blue.WithAlpha(16), blue.WithAlpha(0)],
            new SKPoint(0, 0), new SKPoint(0.2f, 1), [0, 0.4f, 1]);
        series.Pivot = Math.Min(0, 2 * (double)(actual.Min() ?? 0m));
        var (colors, positions) = ExpenseComparisonStops(actual, baseline, accent);
        series.Stroke = ExpenseStroke(colors, positions, accent, 0, 1);
        updateBurnStroke = null;
        if (colors.Distinct().Skip(1).Any())
        {
            var previousStart = 0f;
            var previousEnd = 1f;
            updateBurnStroke = core =>
            {
                var width = core.DrawMarginSize.Width;
                if (width <= 0)
                {
                    return;
                }

                var left = core.DrawMarginLocation.X;
                var start = (float)((burnChart.ScaleDataToPixels(new LvcPointD(0, 0)).X - left) / width);
                var end = (float)((burnChart.ScaleDataToPixels(new LvcPointD(actual.Length - 1, 0)).X - left) / width);
                if (!float.IsFinite(start) || !float.IsFinite(end) || start == end
                    || (Math.Abs(start - previousStart) < 0.001f && Math.Abs(end - previousEnd) < 0.001f))
                {
                    return;
                }

                previousStart = start;
                previousEnd = end;
                series.Stroke = ExpenseStroke(colors, positions, accent, start, end);
            };
        }
        series.GeometrySize = 6;
        series.GeometryFill = Paint("Foreground.White");
        series.GeometryStroke = new LinearGradientPaint(accent, blue)
        {
            StrokeThickness = 1.5f,
            ImageFilter = new DropShadow(0, 0, 2, 2, blue.WithAlpha(120))
        };

        var firstPoint = Array.FindIndex(actual, amount => amount.HasValue);
        var lastPoint = Array.FindLastIndex(actual, amount => amount.HasValue);
        series.PointMeasured += point =>
        {
            if (point.Visual is not { } marker)
            {
                return;
            }

            var isLastPoint = point.Index == lastPoint;
            marker.Opacity = isLastPoint || point.Index == firstPoint || (point.Index + 1) % 5 == 0 ? 1 : 0;
            if (!isLastPoint)
            {
                return;
            }

            const float finalSize = 10;
            marker.Width = finalSize;
            marker.Height = finalSize;
            marker.TranslateTransform = new LvcPoint(-finalSize / 2, -finalSize / 2);
        };
        return series;
    }

    private static LinearGradientPaint ExpenseStroke(SKColor[] colors, float[] positions, SKColor accent, float start, float end) =>
        new(colors, new SKPoint(start, 0.5f), new SKPoint(end, 0.5f), positions)
        {
            StrokeThickness = 3,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            ImageFilter = new DropShadow(0, 0, 2.5f, 2.5f, accent.WithAlpha(82))
        };

    private static (SKColor[] Colors, float[] Positions) ExpenseComparisonStops(decimal?[] actual, decimal?[] baseline, SKColor neutral)
    {
        var above = new SKColor(241, 126, 141);
        var below = new SKColor(103, 221, 162);
        var differences = actual.Select((value, index) => value is { } spent && baseline[index] is { } average
            ? (double)spent - (double)average
            : 0).ToArray();
        var scale = differences.Select(Math.Abs).DefaultIfEmpty().Max();
        if (scale == 0)
        {
            return ([neutral, neutral], [0, 1]);
        }

        if (differences.Length == 1)
        {
            var color = Color(differences[0]);
            return ([color, color], [0, 1]);
        }

        var colors = new List<SKColor>();
        var positions = new List<float>();
        var previous = differences[0];
        Add(0, Color(previous));
        for (var index = 1; index < differences.Length; index++)
        {
            var current = differences[index];
            if (previous != 0 && current != 0 && Math.Sign(previous) != Math.Sign(current))
            {
                var crossing = Math.Abs(previous) / (Math.Abs(previous) + Math.Abs(current));
                Add(index - 1 + crossing, neutral);
            }
            Add(index, Color(current));
            previous = current;
        }
        return ([.. colors], [.. positions]);

        SKColor Color(double difference)
        {
            var intensity = Math.Abs(difference) / scale;
            var target = difference > 0 ? above : below;
            return new SKColor(
                Blend(neutral.Red, target.Red, intensity),
                Blend(neutral.Green, target.Green, intensity),
                Blend(neutral.Blue, target.Blue, intensity));
        }

        static byte Blend(byte from, byte to, double fraction) => (byte)Math.Round(from + (to - from) * fraction);
        void Add(double index, SKColor color)
        {
            positions.Add((float)(index / (differences.Length - 1)));
            colors.Add(color);
        }
    }

    private sealed record MonthChoice(DateOnly Month)
    {
        public string Label => Month.ToString("MM.yyyy", CultureInfo.InvariantCulture);
    }
}
