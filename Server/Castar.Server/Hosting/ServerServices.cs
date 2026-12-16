using System.Net;
using Castar.Models.SettingsModel;
using Castar.Services.Receipts;
using Castar.Services.TelegramBot;
using Castar.Services.TelegramBot.Commands;

namespace Castar.Server;

internal static class ServerServices
{
    internal static void Configure(IServiceCollection services, IConfiguration configuration, ServerActivationState activation)
    {
        var settings = ReadSettings(configuration);
        services.AddCastarData(configuration);
        services.AddExchangeRates();
        services.AddSignalR();
        services.AddHttpContextAccessor();
        services.AddSingleton<BudgetEventPublisher>();
        services.AddSingleton<IBudgetEvents>(provider => provider.GetRequiredService<BudgetEventPublisher>());
        services.AddHostedService(provider => provider.GetRequiredService<BudgetEventPublisher>());
        services.AddSingleton(settings);
        services.AddSingleton(activation);
        services.AddSingleton<IReceiptProvider, SerbiaReceiptProvider>();
        services.AddSingleton<IReceiptProvider>(_ => new Nalog(() =>
        {
            var credentials = settings.NalogFNS;
            return new NetworkCredential(credentials.INN, credentials.Password);
        }));
        services.AddSingleton<ServerSettings>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider => new RecurringPurchaseTelegramNotifications(
            provider.GetRequiredService<IServiceScopeFactory>(), provider.GetRequiredService<ServerSettings>(), settings,
            new HttpClient(), provider.GetRequiredService<ILogger<RecurringPurchaseTelegramNotifications>>()));
        services.AddSingleton(provider => new RecurringPurchaseScheduler(
            provider.GetRequiredService<IServiceScopeFactory>(), provider.GetRequiredService<BudgetEventPublisher>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<RecurringPurchaseScheduler>>(),
            activation.IsBlocked, provider.GetRequiredService<RecurringPurchaseTelegramNotifications>()));
        services.AddSingleton(provider => new ReceiptQueueNotifications(settings,
            provider.GetRequiredService<ILogger<ReceiptQueueNotifications>>(),
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) }));
        services.AddSingleton(provider => new ReceiptImportQueue(
            provider.GetRequiredService<IServiceScopeFactory>(), settings, provider.GetRequiredService<ServerSettings>(),
            provider.GetServices<IReceiptProvider>(), provider.GetRequiredService<ReceiptQueueNotifications>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<ReceiptImportQueue>>(),
            activation.IsBlocked));
        services.AddSingleton<IRecurringPurchaseChanges>(provider => provider.GetRequiredService<RecurringPurchaseScheduler>());
        services.AddSingleton<IReceiptImportQueue>(provider => provider.GetRequiredService<ReceiptImportQueue>());

        if (!activation.VerifyingUpdate)
        {
            services.AddSingleton<Func<ICastarTelegramBotClient>>(provider =>
                provider.GetRequiredService<ICastarTelegramBotClient>);
            services.AddHostedService<TelegramStartupService>();
            services.AddHostedService(provider => provider.GetRequiredService<RecurringPurchaseTelegramNotifications>());
            services.AddHostedService(provider => provider.GetRequiredService<RecurringPurchaseScheduler>());
            services.AddHostedService(provider => provider.GetRequiredService<ReceiptImportQueue>());
            if (!string.IsNullOrWhiteSpace(configuration["Castar:LocalAdminDirectory"]))
            {
                services.AddScoped<LocalReceiptScanner>();
                services.AddHostedService<LocalKeyAdmin>();
            }
        }

        services.AddSingleton<ApiKeyStore>();
        services.AddScoped<CommandHandler>();
        services.AddSingleton<ICastarTelegramBotClient, CastarTelegramBotClient>();
    }

    private static SettingsModel ReadSettings(IConfiguration configuration)
    {
        return new SettingsModel
        {
            Systems = new Systems { IsEnableTelegramBot = configuration.GetValue<bool>("Castar:Telegram:Enabled") },
            TelegramBot = new TelegramBot { TelegramBotApi_KEY = configuration["Castar:Telegram:Token"] },
            Receipts = new ReceiptSettings
            {
                Provider = configuration["Castar:Receipts:Provider"] ?? SerbiaReceiptProvider.ProviderId,
                IsEnabled = configuration.GetValue("Castar:Receipts:Enabled", true)
            },
            NalogFNS = new NalogFNS
            {
                INN = configuration["Castar:Receipts:Nalog:Inn"],
                Password = configuration["Castar:Receipts:Nalog:Password"]
            }
        };
    }
}
