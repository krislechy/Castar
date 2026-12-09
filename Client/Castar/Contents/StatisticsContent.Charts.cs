using Castar.Extensions;
using Castar.Compontents;
using Castar.Statistics;
using LiveChartsCore.Defaults;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.WPF;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AutomationProperties = System.Windows.Automation.AutomationProperties;

namespace Castar.Contents;

public partial class StatisticsContent
{
    private readonly CartesianChart remainingChart;
    private readonly CartesianChart monthlyChart;
    private StatisticsSnapshot? remainingSnapshot;
    private StatisticsCurrency? renderedRemaining;
    private StatisticsCurrency? renderedMonthly;

    private static bool SameCurrency(StatisticsCurrency? old, StatisticsCurrency current) => old is not null
        && old.Currency == current.Currency && old.Income == current.Income && old.Expenses == current.Expenses && old.Balance == current.Balance
        && old.RemainingWarning == current.RemainingWarning
        && old.RemainingPoints.SequenceEqual(current.RemainingPoints) && old.DailyPoints.SequenceEqual(current.DailyPoints)
        && old.MonthlyPoints.SequenceEqual(current.MonthlyPoints);

    private void DrawRemainingSelected()
    {
        var currency = remainingSnapshot?.Currencies.FirstOrDefault(row => row.Currency == SelectedCurrency);
        if (currency is null)
        {
            RemainingPanel.Message("Нет данных об остатке.");
            return;
        }
        RemainingPanel.Message(currency.RemainingWarning);
        if (SameCurrency(renderedRemaining, currency))
        {
            return;
        }

        renderedRemaining = currency;
        Attach(RemainingPanel, remainingChart);
        var points = currency.RemainingPoints;
        var first = points.Count > 0 ? points[0].Date : DateOnly.FromDateTime(Dates.RangeDate.StartDate);
        remainingChart.XAxes = [DayAxis(first, points.Count)];
        remainingChart.YAxes = [AmountAxis()];
        var stride = Math.Max(1, (points.Count + 1999) / 2000);
        var values = points.Select((point, index) => (point, index)).Where(item => item.index % stride == 0 || item.index == points.Count - 1
            || item.index > 0 && points[item.index - 1].Amount.HasValue != item.point.Amount.HasValue)
            .Select(item => item.point.Amount is { } amount ? new ObservablePoint(item.index, (double)amount) : null).ToArray();
        var stroke = Paint("Button.Foreground.Green", 2);
        var minimum = values.Min(point => point?.Y) ?? 0;
        remainingChart.Series = [new LineSeries<ObservablePoint?> { Name = "Остаток", Values = values,
            Fill = new LinearGradientPaint(stroke.Color.WithAlpha(64), stroke.Color.WithAlpha(0), new SKPoint(0, 0), new SKPoint(0, 1)),
            // Keep the fill below the line even for a flat negative balance. LiveCharts clips it to the plot.
            Pivot = Math.Min(0, minimum * 2),
            Stroke = stroke, GeometrySize = 0, EnableNullSplitting = true, LineSmoothness = 0,
            XToolTipLabelFormatter = point => point.Model?.X is { } day ? first.AddDays((int)day).ToString("dd.MM.yyyy") : "",
            YToolTipLabelFormatter = point => point.Model?.X is { } day && points[(int)day].Amount is { } amount
                ? amount.ToRoundedMoneyText(currency.Currency) : "" }];
    }

    private void DrawMonthly()
    {
        var currency = PeriodCurrency;
        if (currency is null)
        {
            MonthlyPanel.Message("Нет операций за период.");
            return;
        }
        if (renderedMonthly?.Currency == currency.Currency && renderedMonthly.MonthlyPoints.SequenceEqual(currency.MonthlyPoints))
        {
            return;
        }

        renderedMonthly = currency;
        Attach(MonthlyPanel, monthlyChart);
        monthlyChart.XAxes = [new Axis { Labels = currency.MonthlyPoints.Select(point => point.Label).ToArray(), LabelsPaint = Paint("Foreground.Gray") }];
        monthlyChart.YAxes = [AmountAxis()];
        monthlyChart.Series =
        [
            Bar("Доходы", "Button.Foreground.Green", currency.MonthlyPoints.Select(point => point.Income), currency.Currency),
            Bar("Расходы", "Highlight", currency.MonthlyPoints.Select(point => point.Expenses), currency.Currency)
        ];
    }

    private ColumnSeries<decimal?> Bar(string title, string color, IEnumerable<decimal?> values, string currency) =>
        new()
        {
            Name = title,
            Values = values.ToArray(),
            Fill = Paint(color),
            Stroke = null,
            YToolTipLabelFormatter = point => point.Model is { } amount ? amount.ToRoundedMoneyText(currency) : ""
        };

    private void DrawHeatmap()
    {
        var currency = PeriodCurrency;
        if (currency is null || currency.DailyPoints.Count == 0)
        {
            HeatPanel.Plot.Children.Clear();
            HeatPanel.Message("Нет операций за период.");
            return;
        }
        HeatPanel.Message("");
        var start = DateOnly.FromDateTime(Dates.RangeDate.StartDate);
        var end = DateOnly.FromDateTime(Dates.RangeDate.EndDate);
        var granularity = HeatmapGranularityFor(start, end);
        var cells = GroupHeatmapCells(currency.DailyPoints, granularity);
        var maximum = cells.Select(cell => Math.Abs(cell.Amount.GetValueOrDefault())).Max();
        var average = cells.Average(cell => cell.Amount);
        Action<DateOnly> open = granularity switch
        {
            ExpenseHeatmapGranularity.Year => year => Dates.SetYear(year.Year),
            ExpenseHeatmapGranularity.Month => month => Dates.SetMonth(month.ToDateTime(TimeOnly.MinValue)),
            _ => day => ExpenseDayRequested?.Invoke(day)
        };
        var periods = cells.GroupBy(cell => granularity switch
            {
                ExpenseHeatmapGranularity.Year => cells[0].Date,
                ExpenseHeatmapGranularity.Month => new DateOnly(cell.Date.Year, 1, 1),
                _ => new DateOnly(cell.Date.Year, cell.Date.Month, 1)
            })
            .Select(group => new ExpenseHeatmapPeriod(group.Key, currency.Currency, granularity, group.ToArray(),
                maximum, average, settings, open)).ToArray();
        if (HeatPanel.Plot.Children.OfType<ItemsControl>().FirstOrDefault() is { } previous &&
            previous.ItemsSource is ExpenseHeatmapPeriod[] old && old.Length == periods.Length &&
            old.Zip(periods).All(pair => pair.First.Start == pair.Second.Start && pair.First.Currency == pair.Second.Currency
                && pair.First.Granularity == pair.Second.Granularity && pair.First.Maximum == pair.Second.Maximum
                && pair.First.Average == pair.Second.Average
                && pair.First.Cells.SequenceEqual(pair.Second.Cells)))
        {
            return;
        }

        var template = new DataTemplate();
        template.VisualTree = new FrameworkElementFactory(typeof(ExpenseHeatmapCalendarView));
        var calendars = new ItemsControl { ItemsSource = periods, ItemTemplate = template };
        HeatPanel.Plot.Children.Clear();
        HeatPanel.Plot.Children.Add(calendars);
    }

    private static ExpenseHeatmapGranularity HeatmapGranularityFor(DateOnly start, DateOnly end)
    {
        if (start.Year < DateOnly.MaxValue.Year && end >= start.AddYears(1))
        {
            return ExpenseHeatmapGranularity.Year;
        }

        if (start < new DateOnly(9999, 12, 1) && end >= start.AddMonths(1))
        {
            return ExpenseHeatmapGranularity.Month;
        }

        return ExpenseHeatmapGranularity.Day;
    }

    private static ExpenseHeatmapCell[] GroupHeatmapCells(IReadOnlyList<StatisticsDailyPoint> days,
        ExpenseHeatmapGranularity granularity)
    {
        if (granularity == ExpenseHeatmapGranularity.Day)
        {
            return days.Select(day => new ExpenseHeatmapCell(day.Date, day.Expenses)).ToArray();
        }

        return days.GroupBy(day => new DateOnly(day.Date.Year,
                granularity == ExpenseHeatmapGranularity.Year ? 1 : day.Date.Month, 1))
            .Select(group => new ExpenseHeatmapCell(group.Key,
                group.Any(day => !day.Expenses.HasValue) ? null : group.Sum(day => day.Expenses!.Value))).ToArray();
    }

    private LineSeries<decimal?> DrawLine(string name, string brush, IEnumerable<decimal?> values, string currency) => new()
    {
        Name = name,
        Values = values.ToArray(),
        Stroke = Paint(brush, 2),
        Fill = null,
        GeometrySize = 0,
        LineSmoothness = 0,
        EnableNullSplitting = true,
        YToolTipLabelFormatter = point => point.Model is { } amount ? amount.ToRoundedMoneyText(currency) : ""
    };

    private Axis DayAxis(DateOnly first, int count) => new()
    {
        MinLimit = -0.5,
        MaxLimit = Math.Max(0.5, count - 0.5),
        MinStep = 1,
        Labeler = day => day >= 0 && day < count ? first.AddDays((int)Math.Round(day)).ToString("dd.MM.yy") : "",
        LabelsPaint = Paint("Foreground.Gray")
    };

    private Axis AmountAxis() => new()
    {
        LabelsPaint = Paint("Foreground.Gray"),
        SeparatorsPaint = Paint("Castar.Divider", 1),
        Labeler = StatisticsAxisLabels.Amount
    };

    private CartesianChart CreateChart(string name, bool legend = false)
    {
        var chart = new CartesianChart
        {
            LegendPosition = legend ? LegendPosition.Top : LegendPosition.Hidden,
            LegendTextPaint = Paint("Foreground.White"),
            TooltipTextPaint = Paint("Foreground.White"),
            TooltipBackgroundPaint = Paint("Main.Background.lvl3")
        };
        chart.SetResourceReference(Control.BackgroundProperty, "Castar.Surface");
        AutomationProperties.SetName(chart, name);
        return chart;
    }

    private static void Attach(StatisticsChartCard card, CartesianChart chart)
    {
        if (card.Plot.Children.Contains(chart))
        {
            return;
        }

        card.Plot.Children.Clear();
        card.Plot.Children.Add(chart);
    }

    private SolidColorPaint Paint(string resource, float stroke = 0)
    {
        var color = ((SolidColorBrush)FindResource(resource)).Color;
        return new SolidColorPaint(new SKColor(color.R, color.G, color.B, color.A)) { StrokeThickness = stroke };
    }
}
