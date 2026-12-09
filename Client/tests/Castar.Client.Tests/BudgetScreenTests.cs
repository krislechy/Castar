using System.Windows.Controls;
using Castar.Api;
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

    private static void Check(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException(name);
        }

        Console.WriteLine("PASS " + name);
    }
}
