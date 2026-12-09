using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Channels;
using Castar.Models.SettingsModel;
using Castar.Services.TelegramBot.Commands;
using Castar.Services.Receipts;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramSettings = Castar.Models.SettingsModel.TelegramBot;

namespace Castar.Services.TelegramBot;

public sealed class CastarTelegramBotClient : ICastarTelegramBotClient
{
    private static readonly UpdateType[] AllowedUpdates = [UpdateType.Message, UpdateType.EditedMessage, UpdateType.CallbackQuery];

    private readonly SettingsModel settings;
    private readonly IServiceScopeFactory scopeFactory;
    private readonly IReceiptProvider[] receiptProviders;
    private readonly object configurationGate = new();
    private readonly Channel<Configuration> changes = Channel.CreateBounded<Configuration>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Task worker;
    private long configurationVersion;
    private int disposed;

    public CastarTelegramBotClient(SettingsModel settings, IServiceScopeFactory scopeFactory,
        IEnumerable<IReceiptProvider>? receiptProviders = null)
    {
        this.settings = settings;
        this.scopeFactory = scopeFactory;
        this.receiptProviders = receiptProviders?.ToArray() ?? [];
        worker = RunAsync();
        settings.TelegramBot.PropertyChanged += OnSettingsChanged;
        settings.Systems.PropertyChanged += OnSettingsChanged;
        QueueConfiguration();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Systems.IsEnableTelegramBot) or nameof(TelegramSettings.TelegramBotApi_KEY))
        {
            QueueConfiguration();
        }
    }

    private void QueueConfiguration()
    {
        lock (configurationGate)
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return;
            }

            var enabled = settings.Systems.IsEnableTelegramBot;
            var token = settings.TelegramBot.TelegramBotApi_KEY?.Trim();
            var version = Interlocked.Increment(ref configurationVersion);
            changes.Writer.TryWrite(new Configuration(version, enabled, token));
        }
    }

    private async Task RunAsync()
    {
        CancellationTokenSource? pollingCancellation = null;
        Task polling = Task.CompletedTask;

        try
        {
            await foreach (var configuration in changes.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (pollingCancellation is not null)
                {
                    pollingCancellation.Cancel();
                    await polling;
                    pollingCancellation.Dispose();
                    pollingCancellation = null;
                }

                if (Volatile.Read(ref disposed) != 0)
                {
                    return;
                }

                if (!configuration.Enabled)
                {
                    PublishStatus(configuration, "Отключено");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(configuration.Token))
                {
                    PublishStatus(configuration, "Токен не заполнен");
                    continue;
                }

                pollingCancellation = new CancellationTokenSource();
                polling = PollAsync(configuration, pollingCancellation.Token);
            }
        }
        finally
        {
            if (pollingCancellation is not null)
            {
                using (pollingCancellation)
                {
                    pollingCancellation.Cancel();
                    await polling;
                }
            }
        }
    }

    private async Task PollAsync(Configuration configuration, CancellationToken cancellationToken)
    {
        try
        {
            using var transport = new HttpClientHandler();
            using var httpClient = new HttpClient(transport, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(45) };
            using var pollHttpClient = new HttpClient(transport, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(65) };
            var bot = new TelegramBotClient(configuration.Token!, httpClient, cancellationToken);
            // The polling loop applies RetryAfter and backoff. Other bot operations keep the SDK's policy.
            var poller = new TelegramBotClient(new TelegramBotClientOptions(configuration.Token!) { RetryThreshold = 0 },
                pollHttpClient, cancellationToken);
            var entrySessions = new BudgetEntrySessions();
            int? offset = null;
            var failures = 0;
            PublishStatus(configuration, "Подключение...");
            using var operations = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var menu = (Username: (string?)null, Configured: false);
            Task<(string? Username, bool Configured)>? menuAttempt = BotMenu.ConfigureAsync(bot, operations.Token);
            var nextMenuAttempt = DateTimeOffset.UtcNow.AddMinutes(1);
            await using var dispatcher = new TelegramUpdateDispatcher(
                (update, token) => HandleUpdateAsync(bot, update, entrySessions, menu.Username, token),
                receiptProviders, cancellationToken);
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    Update[] updates;
                    try
                    {
                        updates = await poller.GetUpdates(offset, timeout: 50, allowedUpdates: AllowedUpdates,
                            cancellationToken: cancellationToken);
                    }
                    catch (ApiRequestException ex) when (ex.ErrorCode is 401 or 404)
                    {
                        PublishStatus(configuration, "Проверьте токен Telegram");
                        return;
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        LogError(ex);
                        var apiError = ex as ApiRequestException;
                        PublishStatus(configuration, apiError?.ErrorCode == 409
                            ? "Конфликт подключения Telegram" : "Ошибка подключения к Telegram");
                        var delay = PollRetryDelay(failures, apiError?.ErrorCode, apiError?.Parameters?.RetryAfter);
                        failures = Math.Min(failures + 1, 5);
                        await Task.Delay(delay, cancellationToken);
                        continue;
                    }

                    failures = 0;
                    PublishStatus(configuration, "Подключено");
                    if (menuAttempt is { IsCompleted: true })
                    {
                        var retry = await menuAttempt;
                        menu = (retry.Username ?? menu.Username, retry.Configured);
                        menuAttempt = null;
                        nextMenuAttempt = DateTimeOffset.UtcNow.AddMinutes(1);
                    }
                    if (!menu.Configured && menuAttempt is null && DateTimeOffset.UtcNow >= nextMenuAttempt)
                    {
                        menuAttempt = BotMenu.ConfigureAsync(bot, operations.Token);
                    }
                    foreach (var update in updates)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        dispatcher.Dispatch(update);
                        offset = update.Id + 1;
                    }
                }
            }
            finally
            {
                await operations.CancelAsync();
                await AwaitMenuShutdownAsync(menuAttempt, operations.Token);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (ArgumentException)
        {
            PublishStatus(configuration, "Проверьте токен Telegram");
        }
        catch (Exception ex)
        {
            LogError(ex);
            PublishStatus(configuration, "Ошибка подключения к Telegram");
        }
    }

    private static async Task AwaitMenuShutdownAsync(Task? menuAttempt, CancellationToken token)
    {
        if (menuAttempt is null)
        {
            return;
        }

        try
        {
            await menuAttempt;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
    }

    internal static TimeSpan PollRetryDelay(int failures, int? statusCode, int? retryAfterSeconds)
    {
        const int maximumSeconds = 300;
        var baseSeconds = Math.Max(10 * (1 << Math.Min(failures, 5)), statusCode == 409 ? 60 : 0);
        var localDelay = Math.Min(maximumSeconds, baseSeconds * (1 + Random.Shared.NextDouble() / 5));
        return TimeSpan.FromSeconds(Math.Max(localDelay, retryAfterSeconds ?? 0));
    }

    private async Task HandleUpdateAsync(ITelegramBotClient client, Update update, BudgetEntrySessions entrySessions,
        string? botUsername, CancellationToken cancellationToken)
    {
        var message = update.Message ?? update.EditedMessage;
        if (message is null && update.CallbackQuery is null)
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<CommandHandler>();
            if (await handler.HandleBudgetEntryWizardAsync(client, update, entrySessions, botUsername, cancellationToken))
            {
                return;
            }

            if (message is not null)
            {
                await handler.HandleAsync(client, message, update.EditedMessage is not null, cancellationToken, botUsername);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogError(ex);
            if (message?.Chat.Type == ChatType.Private || update.CallbackQuery is not null)
            {
                try
                {
                    if (update.CallbackQuery is { } callback)
                    {
                        await client.AnswerCallbackQuery(callback.Id, "Не удалось обработать действие.", cancellationToken: cancellationToken);
                    }
                    else if (message is not null)
                    {
                        await client.SendMessage(message.Chat.Id,
                            "Не удалось обработать сообщение. Проверьте подключение и настройки приложения.",
                            cancellationToken: cancellationToken);
                    }
                }
                catch (Exception sendError) when (!cancellationToken.IsCancellationRequested)
                {
                    LogError(sendError);
                }
            }
        }
    }

    private void PublishStatus(Configuration configuration, string status)
    {
        if (Volatile.Read(ref disposed) == 0 && Volatile.Read(ref configurationVersion) == configuration.Version)
        {
            settings.TelegramBot.Status = status;
        }
    }

    internal static void LogError(Exception exception)
    {
        var description = exception is ApiRequestException apiError
            ? $"Telegram API error {apiError.ErrorCode}"
            : exception.GetType().Name;
        Trace.TraceWarning("Castar Telegram: {0}", description);
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            settings.TelegramBot.PropertyChanged -= OnSettingsChanged;
            settings.Systems.PropertyChanged -= OnSettingsChanged;
            changes.Writer.TryComplete();
        }

        await worker.ConfigureAwait(false);
    }

    private sealed record Configuration(long Version, bool Enabled, string? Token);
}
