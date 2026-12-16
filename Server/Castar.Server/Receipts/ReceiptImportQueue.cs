using Castar.Backend.Persistence;
using Castar.Backend.Features.Receipts;
using Castar.Models.SettingsModel;
using Castar.Services.Receipts;
using Castar.Services.TelegramBot;

namespace Castar.Server;

internal sealed class ReceiptImportQueue : BackgroundService, IReceiptImportQueue
{
    private readonly IServiceScopeFactory scopes;
    private readonly SettingsModel settings;
    private readonly ServerSettings serverSettings;
    private readonly IEnumerable<IReceiptProvider> providers;
    private readonly ReceiptQueueNotifications notifications;
    private readonly TimeProvider clock;
    private readonly ILogger<ReceiptImportQueue> logger;
    private readonly Func<bool> activationPending;

    public ReceiptImportQueue(IServiceScopeFactory scopes, SettingsModel settings,
        ServerSettings serverSettings, IEnumerable<IReceiptProvider> providers, ReceiptQueueNotifications notifications,
        TimeProvider clock, ILogger<ReceiptImportQueue> logger, Func<bool> activationPending)
    {
        this.scopes = scopes;
        this.settings = settings;
        this.serverSettings = serverSettings;
        this.providers = providers;
        this.notifications = notifications;
        this.clock = clock;
        this.logger = logger;
        this.activationPending = activationPending;
    }

    private readonly SemaphoreSlim changed = new(0, 1);
    private const int MaximumConcurrentReceipts = 4;
    private const string NotificationPrefix = "receipt-notify:";
    private readonly Dictionary<string, Task> running = [];
    private readonly OrderedDictionary<string, string> scanResults = new();
    private long settingsRevision;
    private (long Revision, int RetryMinutes)? reconciledSchedule;
    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public async Task<ReceiptSubmissionResult> SubmitAsync(ReceiptRetryRequest request, CancellationToken token)
    {
        var receiptSettings = settings.Receipts;
        if (!receiptSettings.IsEnabled)
        {
            return new(false, Error: "Импорт чеков отключён в настройках.");
        }

        var source = request.Source.Trim();
        var provider = providers.FirstOrDefault(candidate => candidate.CanHandle(source));
        if (provider is null || source.Any(char.IsControl))
        {
            return new(false);
        }

        if (provider.Id == Nalog.ProviderId)
        {
            if (!IsFiscalQuery(source))
            {
                return new(false);
            }
            if (string.IsNullOrWhiteSpace(settings.NalogFNS.INN) || string.IsNullOrWhiteSpace(settings.NalogFNS.Password))
            {
                return new(false, Error: "Для российских чеков укажите данные ФНС в настройках сервера.");
            }
        }

        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserQueries>();
        var owner = await users.FindAsync(request.UserId, token);
        if (owner is null || request.ChatId != 0 && owner.TelegramId != request.TelegramUserId)
        {
            return new(false, Error: "Пользователь больше не зарегистрирован.");
        }

        var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
        var revision = Interlocked.Read(ref settingsRevision);
        var submission = new ReceiptRetrySubmission(provider.Id, source, owner.Id,
            request.TelegramUserId, request.ChatId, request.MessageId);
        var key = ReceiptRetryQueue.GetKey(provider.Id, source);
        if (!await queue.EnqueueAsync(submission, UtcNow, null, receiptSettings.RetryMinutes, token))
        {
            var due = await queue.GetNextAttemptUtcAsync(provider.Id, source, token);
            var message = due > UtcNow
                ? $"Этот чек уже в очереди. Следующая попытка: {due:dd.MM.yyyy HH:mm:ss} UTC."
                : "Этот чек уже в очереди.";
            return new(false, key, message);
        }

        if (request.ChatId == 0)
        {
            lock (scanResults)
            {
                scanResults.Remove(key);
            }
        }
        if (revision != Interlocked.Read(ref settingsRevision) || receiptSettings.RetryMinutes != settings.Receipts.RetryMinutes)
        {
            Interlocked.Increment(ref settingsRevision);
        }

        Wake();
        return new(true, key);
    }

    private static bool IsFiscalQuery(string source)
    {
        var fields = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(source);
        foreach (var key in new[] { "t", "s", "fn", "i", "fp", "n" })
        {
            if (!fields.TryGetValue(key, out var value) || value.Count != 1 || string.IsNullOrWhiteSpace(value[0]))
            {
                return false;
            }
        }
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        serverSettings.Changed += OnSettingsChanged;
        try
        {
            while (activationPending())
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), clock, stoppingToken);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                DateTime? next;
                try
                {
                    next = await RunNextAsync(stoppingToken);
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("Сбой обработки очереди чеков ({ErrorType}).", error.GetType().Name);
                    next = UtcNow.AddMinutes(1);
                }

                if (next is null)
                {
                    await changed.WaitAsync(stoppingToken);
                    continue;
                }

                // Recheck calendar time after short waits: system sleep can pause a relative timeout.
                // The deadline stays in memory, so these checks do not read SQLite.
                while (next.Value > UtcNow)
                {
                    var delay = next.Value - UtcNow;
                    if (delay <= TimeSpan.Zero ||
                        await changed.WaitAsync(delay < TimeSpan.FromMinutes(1) ? delay : TimeSpan.FromMinutes(1),
                            stoppingToken))
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            serverSettings.Changed -= OnSettingsChanged;
            await Task.WhenAll(running.Values);
        }
    }

    private async Task<DateTime?> RunNextAsync(CancellationToken cancellationToken)
    {
        foreach (var key in running.Where(entry => entry.Value.IsCompleted).Select(entry => entry.Key).ToArray())
        {
            running.Remove(key);
        }
        if (running.Count >= MaximumConcurrentReceipts)
        {
            return null;
        }
        var revision = Interlocked.Read(ref settingsRevision);
        var receiptSettings = settings.Receipts;
        var telegramEnabled = settings.Systems.IsEnableTelegramBot &&
            !string.IsNullOrWhiteSpace(settings.TelegramBot.TelegramBotApi_KEY);
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
        var schedule = (revision, receiptSettings.RetryMinutes);
        if (receiptSettings.IsEnabled && reconciledSchedule != schedule)
        {
            await queue.ReconcileScheduleAsync(receiptSettings.RetryMinutes, cancellationToken);
            reconciledSchedule = schedule;
        }
        var receipt = await queue.GetNextAsync(receiptSettings.IsEnabled, cancellationToken, running.Keys.ToArray(), telegramEnabled);
        var now = UtcNow;
        if (receipt is null || receipt.NextAttemptUtc > now)
        {
            return receipt?.NextAttemptUtc;
        }
        var processing = ProcessQueuedReceiptAsync(receipt.Key, cancellationToken);
        running.Add(receipt.Key, processing);
        _ = processing.ContinueWith(_ => Wake(), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return UtcNow;
    }

    private async Task ProcessQueuedReceiptAsync(string key, CancellationToken token)
    {
        await Task.Yield();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
            var receipt = await queue.FindAsync(key, token);
            if (receipt is null || receipt.NextAttemptUtc > UtcNow)
            {
                return;
            }
            if (receipt.Result is null)
            {
                await ProcessAsync(queue, receipt, token);
            }
            if (receipt.Result is not null)
            {
                var broadcast = receipt.Result.StartsWith(NotificationPrefix, StringComparison.Ordinal);
                if (receipt.ChatId == 0)
                {
                    RecordScanResult(receipt.Key, broadcast ? string.Empty : receipt.Result);
                }

                TimeSpan? delay = null;
                if (broadcast)
                {
                    var users = scope.ServiceProvider.GetRequiredService<UserQueries>();
                    await notifications.BroadcastAsync(users, receipt, receipt.Result[NotificationPrefix.Length..], token);
                }
                else if (receipt.ChatId != 0)
                {
                    delay = await notifications.DeliverAsync(receipt, token);
                }
                await queue.CompleteDeliveryAsync(receipt, UtcNow, delay, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error)
        {
            logger.LogWarning("Сбой обработки чека ({ErrorType}).", error.GetType().Name);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
                await queue.DeferFailedAttemptAsync(key, UtcNow.AddMinutes(1), token);
            }
            catch (Exception retryError) when (!token.IsCancellationRequested)
            {
                logger.LogWarning("Не удалось отложить повтор чека ({ErrorType}).", retryError.GetType().Name);
                await Task.Delay(TimeSpan.FromMinutes(1), clock, token);
            }
        }
    }

    private async Task ProcessAsync(ReceiptRetryQueue queue, QueuedReceipt receipt, CancellationToken cancellationToken)
    {
        var provider = providers.SingleOrDefault(candidate => candidate.Id == receipt.ProviderId);
        var owner = await queue.GetRegisteredOwnerNameAsync(receipt, cancellationToken);
        if (owner is null || provider is null)
        {
            var result = owner is null ? "Чек не добавлен: пользователь больше не зарегистрирован."
                : "Чек не добавлен: поставщик больше не доступен в Castar.";
            await queue.SetFailureAsync(receipt, result, cancellationToken);
            return;
        }
        Receipt data;
        try
        {
            data = await provider.GetReceiptAsync(receipt.Source, cancellationToken);
        }
        catch (Exception error) when (ReceiptProviderFailure.IsTemporary(error, cancellationToken))
        {
            await queue.RescheduleAsync(receipt, UtcNow, (error as ReceiptProviderUnavailableException)?.RetryAfterUtc,
                settings.Receipts.RetryMinutes, cancellationToken);
            if (receipt.ChatId != 0 && receipt.AcknowledgementMessageId is null)
            {
                var acknowledgement = await notifications.NotifyRetryAsync(receipt, cancellationToken);
                if (acknowledgement is { } messageId)
                {
                    await queue.SetAcknowledgementAsync(receipt.ProviderId, receipt.Source, messageId, cancellationToken);
                }
            }
            return;
        }
        catch (Exception error) when (ReceiptProviderFailure.GetPermanentMessage(error) is { } message)
        {
            await queue.SetFailureAsync(receipt, $"Чек не добавлен: {message}", cancellationToken);
            return;
        }
        var purchase = ReceiptPurchase.Create(data, receipt.Source, receipt.MessageId);
        var successResult = NotificationPrefix + TelegramNotificationDelivery.FormatReceipt(settings, owner, data);
        await queue.CompleteImportAsync(receipt, purchase, provider.Id, data.Id, successResult, cancellationToken);
    }

    internal string? GetScanResult(string key)
    {
        lock (scanResults)
        {
            return scanResults.GetValueOrDefault(key);
        }
    }

    private void RecordScanResult(string key, string result)
    {
        lock (scanResults)
        {
            if (scanResults.Count >= 128)
            {
                scanResults.RemoveAt(0);
            }

            scanResults[key] = result;
        }
    }

    private void OnSettingsChanged()
    {
        Interlocked.Increment(ref settingsRevision);
        Wake();
    }

    private void Wake()
    {
        try
        {
            changed.Release();
        }
        catch (SemaphoreFullException)
        {
            return;
        }
    }
}
