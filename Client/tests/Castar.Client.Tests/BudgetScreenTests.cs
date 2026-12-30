using System.Windows.Controls;
using Castar.Api;
using Castar.Compontents;
using Castar.Extensions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Castar.Contents;
using Castar.Converters;
using Castar.Currency;
using Castar.ServerConnection;
using Castar.Settings;
using Castar.Statistics;
using Castar.Updates;

namespace Castar.Client.Tests;

internal static class BudgetScreenTests
{
    internal static void Run()
    {
        VerifyPurchaseProjection();

        var settings = new ClientSettings();
        using var server = new CastarServerClient(settings);
        using var exchangeRates = new HistoricalExchangeRates(server);
        using var updates = new GitHubUpdateService();
        var statistics = new BudgetStatistics(server, exchangeRates, dayCachePath: null);

        var purchases = new PurchasesContent(server, settings, exchangeRates);
        var incomes = new IncomesContent(server, settings, exchangeRates);
        var dashboard = new StatisticsContent(statistics, server, settings);
        var settingsScreen = new SettingsContent(settings, server, updates, exchangeRates);
        Check(purchases.FindName("PurchasesList") is ListView { ItemsSource: not null },
            "purchases screen binds its collection");
        VerifyPurchaseMergeMenu(purchases);
        Check(incomes.DataContext is IncomesViewModel && incomes.FindName("IncomesListView") is ListView,
            "incomes screen loads its view model");
        Check(dashboard.FindName("Totals") is ItemsControl,
            "statistics screen loads its totals and chart controls");
        Check(settingsScreen.DataContext is SettingsViewModel { CurrencyOptions.Count: > 1 },
            "settings screen loads its view model and currency choices");
        var converter = new HEXConverter();
        var invalid = converter.ConvertBack("#ggg", typeof(System.Drawing.Color), null!,
            System.Globalization.CultureInfo.InvariantCulture);
        Check(invalid is -1, "invalid HTML colors keep the existing fallback");
    }

    private static void VerifyPurchaseProjection()
    {
        var rateDate = new DateOnly(2026, 12, 1);
        var item = new PurchaseItemDto(Guid.NewGuid(), "Товар", null, 1, 1.25m, 1.25m) { Currency = "USD" };
        var source = new PurchaseDto(Guid.NewGuid(), Guid.NewGuid(), "Покупка", 12m, "EUR", 0,
            new DateTime(2026, 12, 3), null, null, [item])
        {
            RateDate = rateDate,
            ReceiptDate = new DateOnly(2026, 12, 2),
            Revision = 1
        };
        var keys = PurchaseRow.RateKeys(source).ToArray();
        (string? Currency, DateOnly Date)[] expected = [("EUR", rateDate), ("USD", rateDate)];
        Check(keys.SequenceEqual(expected),
            "purchase rate keys keep the original currencies and rate date");

        var rates = new Dictionary<(string Currency, DateOnly Date), decimal>
        {
            [("EUR", rateDate)] = 2m,
            [("USD", rateDate)] = 3m
        };
        var row = new PurchaseRow(source, "RSD", rates, null);
        Check(row.DisplayTotal == 24m && row.Items.Single().SelectionTotal == 3.75m && !row.Items[0].CanDelete,
            "purchase row keeps converted totals and fiscal item restrictions");

        var undated = source with { RateDate = null, ReceiptDate = null, AddedOn = null };
        Check(!PurchaseRow.RateKeys(undated).Any(), "undated purchases request no currency rate");
    }

    private static void VerifyPurchaseMergeMenu(PurchasesContent purchases)
    {
        var date = new DateOnly(2026, 12, 1);
        var manual = new PurchaseDto(Guid.NewGuid(), Guid.NewGuid(), "Ручная покупка", 0, "RSD", 0, date.ToDateTime(TimeOnly.MinValue), null, null, [])
        {
            Revision = 0,
            RateDate = date,
            CanMerge = true
        };
        var rates = new Dictionary<(string, DateOnly), decimal>();
        var target = new PurchaseRow(manual, "RSD", rates, null);
        var source = new PurchaseRow(manual with { Id = Guid.NewGuid(), IsTechnical = true }, "RSD", rates, null);
        var receipt = new PurchaseRow(manual with { Id = Guid.NewGuid(), CanMerge = false, IsFiscalReceipt = true }, "RSD", rates, null);
        var otherDate = new PurchaseRow(manual with { Id = Guid.NewGuid(), RateDate = date.AddDays(1) }, "RSD", rates, null);
        var list = (ListView)purchases.FindName("PurchasesList");
        list.ItemsSource = new[] { target, source, receipt, otherDate };
        var window = new Window { Content = purchases, Width = 1100, Height = 700, ShowInTaskbar = false };
        var application = Application.Current;
        application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        window.Show();
        try
        {
            window.UpdateLayout();
            var container = (ListViewItem)list.ItemContainerGenerator.ContainerFromItem(target);
            var technical = (ListViewItem)list.ItemContainerGenerator.ContainerFromItem(source);
            var warning = purchases.FindResource("Warning.Svg.Brush");
            Check(container.GetVisualDescendants<UserAvatar>().Single().IsVisible &&
                !technical.GetVisualDescendants<UserAvatar>().Single().IsVisible &&
                technical.GetVisualDescendants<ContentControl>().Single(x => x.Name == "TechnicalWarning").IsVisible,
                "technical warning replaces only the technical avatar");
            var amount = technical.GetVisualDescendants<MoneyAmount>().Single();
            Check(technical.GetVisualDescendants<TextBlock>().Single(x => x.Name == "PurchaseTitle").Foreground == warning &&
                amount.Foreground == warning && ((TextBlock)amount.FindName("OriginalAmount")).Foreground == warning,
                "technical title and both amounts use the warning color");
            var editor = new PurchaseEditor(source.Source);
            var flag = (CheckBox)editor.FindName("TechnicalPurchase");
            Check(flag.IsChecked == true, "editor restores technical flag");
            flag.IsChecked = false;
            Check(editor.Validate().Result && editor.Result?.IsTechnical == false, "editor clears technical flag");
            var menu = (ContextMenu)purchases.FindResource("PurchaseRowMenu");
            var merge = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Объединить покупки"));
            var cases = new[]
            {
                (source, Visibility.Visible, true, "compatible manual purchases"),
                (receipt, Visibility.Collapsed, false, "selection with a receipt"),
                (otherDate, Visibility.Visible, false, "different rate dates")
            };
            foreach (var (selected, visibility, enabled, scenario) in cases)
            {
                list.SelectedItems.Clear();
                list.SelectedItems.Add(target);
                list.SelectedItems.Add(selected);
                container.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent });
                container.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.PreviewMouseRightButtonUpEvent });
                var opened = menu.IsOpen;
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Check(opened && list.SelectedItems.Count == 2 && merge.Visibility == visibility && merge.IsEnabled == enabled,
                    $"right-click merge menu for {scenario} (open {opened}, selected {list.SelectedItems.Count}, visibility {merge.Visibility}, enabled {merge.IsEnabled})");
                menu.IsOpen = false;
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException(name);
        }

        Console.WriteLine("PASS " + name);
    }
}
