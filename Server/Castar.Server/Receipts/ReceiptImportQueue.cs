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
    private readonly Dictionary<string, Task> running = [];
    private long settingsRevision;
    private (long Revision, int RetryMinutes)? reconciledSchedule;
    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public async Task<bool> ContainsAsync(string providerId, string source, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
        return await queue.ContainsAsync(providerId, source, cancellationToken);
    }

    public async Task<DateTime?> GetNextAttemptUtcAsync(string providerId, string source, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
        return await queue.GetNextAttemptUtcAsync(providerId, source, cancellationToken);
    }

    public async Task<bool> EnqueueAsync(ReceiptRetryRequest request, DateTime? retryAfterUtc, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
        var revision = Interlocked.Read(ref settingsRevision);
        var retryMinutes = settings.Receipts.RetryMinutes;
        var submission = new ReceiptRetrySubmission(request.ProviderId, request.Source, request.UserId,
            request.TelegramUserId, request.ChatId, request.MessageId);
        if (!await queue.EnqueueAsync(submission, UtcNow, retryAfterUtc, retryMinutes, cancellationToken))
        {
            return false;
        }
        // Settings can change before this insert commits, after the worker has already rescheduled existing rows.
        if (revision != Interlocked.Read(ref settingsRevision) || retryMinutes != settings.Receipts.RetryMinutes)
        {
            Interlocked.Increment(ref settingsRevision);
        }
        Wake();
        return true;
    }

    public async Task SetAcknowledgementAsync(string providerId, string source, int messageId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
        await queue.SetAcknowledgementAsync(providerId, source, messageId, cancellationToken);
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
        if (!settings.Systems.IsEnableTelegramBot || string.IsNullOrWhiteSpace(settings.TelegramBot.TelegramBotApi_KEY))
        {
            return null;
        }
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
        var schedule = (revision, receiptSettings.RetryMinutes);
        if (receiptSettings.IsEnabled && reconciledSchedule != schedule)
        {
            await queue.ReconcileScheduleAsync(receiptSettings.RetryMinutes, cancellationToken);
            reconciledSchedule = schedule;
        }
        var receipt = await queue.GetNextAsync(receiptSettings.IsEnabled, cancellationToken, running.Keys.ToArray());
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
                var delay = await notifications.DeliverAsync(receipt, token);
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
        var hasOwner = await queue.HasRegisteredOwnerAsync(receipt, cancellationToken);
        if (!hasOwner || provider is null)
        {
            var result = !hasOwner ? "Чек не добавлен: пользователь больше не зарегистрирован."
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
            return;
        }
        catch (Exception error) when (ReceiptProviderFailure.GetPermanentMessage(error) is { } message)
        {
            await queue.SetFailureAsync(receipt, $"Чек не добавлен: {message}", cancellationToken);
            return;
        }
        var purchase = ReceiptPurchase.Create(data, receipt.Source, receipt.MessageId);
        var successResult = $"Чек добавлен. {data.Name} — {data.Total:F2} {data.Currency}";
        await queue.CompleteImportAsync(receipt, purchase, provider.Id, data.Id, successResult, cancellationToken);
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
