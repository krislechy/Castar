using Castar.Compontents;
using Castar.Currency;
using Castar.LocalAi;
using Castar.ServerConnection;
using Castar.Settings;
using Castar.Updates;
using System;
using System.IO;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Castar.Contents;

public partial class SettingsContent : UserControl
{
    private readonly ClientSettings settings;
    private readonly CastarServerClient server;
    private readonly BudgetEventConnection? events;
    private readonly HistoricalExchangeRates exchangeRates;
    private readonly SettingsViewModel context;
    private bool preloadStarted;
    private PasswordBox? telegramTokenInput;
    internal Func<Task>? ClearChartCacheAsync
    {
        get; set;
    }
    internal event Action? ScreenClosed;

    public SettingsContent(ClientSettings settings, CastarServerClient server, GitHubUpdateService updateService,
        HistoricalExchangeRates exchangeRates, BudgetEventConnection? events = null, LocalAiService? localAi = null)
    {
        this.settings = settings;
        this.server = server;
        this.events = events;
        this.updateService = updateService;
        this.exchangeRates = exchangeRates;
        context = new SettingsViewModel(settings, new ServerSettingsViewModel(server));
        context.ServerConfiguration.CredentialsCleared += (_, _) => telegramTokenInput?.Clear();
        context.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(SettingsViewModel.ServerAddress))
            {
                RefreshConnectionStatus();
            }
        };
        context.ServerConfiguration.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ServerSettingsViewModel.SavedManualCurrency))
            {
                context.RefreshCurrencyOptions();
            }
        };
        settings.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ClientSettings.DisplayCurrency))
            {
                context.RefreshCurrencyOptions();
            }
        };
        context.RefreshCurrencyOptions();
        server.ConnectionChanged += Server_ConnectionChanged;
        if (events is not null)
        {
            events.ConfigurationChanged += Configuration_Changed;
            events.Synchronized += ConnectionSynchronized;
            events.Disconnected += ConnectionLost;
        }
        DataContext = context;
        InitializeComponent();
        if (localAi is null)
        {
            LocalAiSectionButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            LocalAiSettingsHost.Content = new LocalAiSettingsContent(settings, localAi);
        }
    }

    internal Task PreloadAsync()
    {
        if (preloadStarted)
        {
            return Task.CompletedTask;
        }

        preloadStarted = true;
        return Task.WhenAll(LoadServerSettingsAsync(), LoadUsersAsync(verifyConnection: events?.IsSynchronized != true));
    }

    internal void CloseScreen()
    {
        backupRequest?.Cancel();
        BackToSectionMenu();
        ApiKeyInput.Clear();
        context.IsApiKeyEditorVisible = false;
        context.ServerConfiguration.ClearSensitiveDraft();
        ScreenClosed?.Invoke();
    }

    private async void ClearChartCache_Click(object sender, RoutedEventArgs e)
    {
        if (ClearChartCacheAsync is not { } clear)
        {
            return;
        }

        await ButtonLoading.RunAsync(sender, async () =>
        {
            ChartCacheStatus.Text = "";
            try
            {
                await clear();
                ChartCacheStatus.Text = "Кеш графиков очищен.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
            {
                ChartCacheStatus.Text = "Не удалось очистить кеш графиков.";
            }
        });
    }

    private Task LoadServerSettingsAsync()
    {
        var connection = settings.ServerConnection;
        return context.ServerConfiguration.OpenAsync(connection.ServerUrl, connection.ProtectedApiKey);
    }

    private async void SaveServerSettings_Click(object sender, RoutedEventArgs e) =>
        await ButtonLoading.RunAsync(sender, () => context.ServerConfiguration.SaveAsync());

    private async void ReloadServerSettings_Click(object sender, RoutedEventArgs e) =>
        await ButtonLoading.RunAsync(sender, () => context.ServerConfiguration.ReloadAsync());

    private void ConfigureManualCurrencies_Click(object sender, RoutedEventArgs e)
    {
        var viewModel = context.ServerConfiguration;
        if (!viewModel.CanEdit || viewModel.ManualCurrency is not { } original)
        {
            return;
        }

        var panel = new ManualCurrencyPanel(exchangeRates, original);
        OpenNestedSettings((Button)sender, "Валюты ручного ввода", panel,
            () => viewModel.CanEdit && ReferenceEquals(viewModel.ManualCurrency, original), panel.Validate,
            () => viewModel.SetManualCurrency(original, panel.CreateResult()), panel.CancelCatalog);
    }

    private void TelegramToken_PasswordChanged(object sender, RoutedEventArgs e)
    {
        telegramTokenInput = (PasswordBox)sender;
        context.ServerConfiguration.EnterTelegramToken(telegramTokenInput.Password);
    }

    private void ConfigureReceiptCredentials_Click(object sender, RoutedEventArgs e)
    {
        var viewModel = context.ServerConfiguration;
        if (!viewModel.CanEdit || !viewModel.ShowReceiptCredentials || viewModel.AuthenticationProfile is not { } profile)
        {
            return;
        }

        var panel = new ReceiptCredentialsPanel(profile.Fields);
        OpenNestedSettings((Button)sender, "Данные для входа", panel,
            () => viewModel.CanEdit && viewModel.ShowReceiptCredentials && ReferenceEquals(viewModel.AuthenticationProfile, profile),
            panel.Validate, () => viewModel.SetReceiptCredentials(profile, panel.Values));
    }
}
