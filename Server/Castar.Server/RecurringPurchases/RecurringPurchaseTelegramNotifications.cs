using System.Threading.Channels;
using Castar.Models.DataBase;
using Castar.Models.SettingsModel;
using Castar.Services.TelegramBot;
using Telegram.Bot;

namespace Castar.Server;

internal sealed class RecurringPurchaseTelegramNotifications(
    IServiceScopeFactory scopes, ServerSettings serverSettings, SettingsModel settings, HttpClient httpClient,
    ILogger<RecurringPurchaseTelegramNotifications> logger) : BackgroundService
{
    private readonly Channel<Purchase> pending = Channel.CreateBounded<Purchase>(
        new BoundedChannelOptions(256) { SingleReader = true });

    public void Queue(Purchase purchase)
    {
        if (!CanSend())
        {
            return;
        }

        if (!pending.Writer.TryWrite(purchase))
        {
            logger.LogWarning("Очередь уведомлений о покупках по подпискам заполнена.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var purchase in pending.Reader.ReadAllAsync(stoppingToken))
        {
            var apiToken = settings.TelegramBot.TelegramBotApi_KEY?.Trim();
            if (!CanSend() || string.IsNullOrEmpty(apiToken))
            {
                continue;
            }

            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            attempt.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                var totals = string.Join(" · ", purchase.GetAmountsByCurrency()
                    .Select(total => TelegramNotificationDelivery.FormatManualAmount(total.Amount, total.Currency)));
                var message = $"Добавлена покупка по подписке «{purchase.Name}» — {totals}";
                await using var scope = scopes.CreateAsyncScope();
                var users = scope.ServiceProvider.GetRequiredService<UserQueries>();
                var bot = new TelegramBotClient(apiToken, httpClient);
                await TelegramNotificationDelivery.NotifyUsersAsync(users, bot, message, attempt.Token);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Сбой отправки уведомления о подписке в Telegram ({ErrorType}).",
                    error.GetType().Name);
            }
        }
    }

    private bool CanSend() => settings.Systems.IsEnableTelegramBot &&
        serverSettings.ReadRecurringPurchaseNotifications().Enabled;

    public override void Dispose()
    {
        base.Dispose();
        httpClient.Dispose();
    }
}
