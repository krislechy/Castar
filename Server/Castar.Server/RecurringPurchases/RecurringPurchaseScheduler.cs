using System.Threading.Channels;
using Castar.Api;

namespace Castar.Server;

internal sealed class RecurringPurchaseScheduler : BackgroundService, IRecurringPurchaseChanges
{
    private readonly IServiceScopeFactory scopes;
    private readonly BudgetEventPublisher events;
    private readonly TimeProvider clock;
    private readonly ILogger<RecurringPurchaseScheduler> logger;
    private readonly Func<bool> activationPending;
    private readonly RecurringPurchaseTelegramNotifications notifications;

    public RecurringPurchaseScheduler(
        IServiceScopeFactory scopes, BudgetEventPublisher events, TimeProvider clock,
        ILogger<RecurringPurchaseScheduler> logger, Func<bool> activationPending,
        RecurringPurchaseTelegramNotifications notifications)
    {
        this.scopes = scopes;
        this.events = events;
        this.clock = clock;
        this.logger = logger;
        this.activationPending = activationPending;
        this.notifications = notifications;
    }
    private readonly Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });

    public void Changed()
    {
        events.QueueSynchronization(ServerSynchronization.RecurringPurchases);
        changes.Writer.TryWrite(true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (activationPending())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), clock, stoppingToken);
        }

        var consecutive = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (changes.Reader.TryRead(out _))
                {
                }
                var next = await RunNextAsync(stoppingToken);
                if (next is { } due && due <= clock.GetUtcNow().UtcDateTime)
                {
                    // Leave a chance for user edits and other database writers when catching up after downtime.
                    if (++consecutive == 32)
                    {
                        consecutive = 0;
                        await Task.Delay(TimeSpan.FromMilliseconds(100), clock, stoppingToken);
                    }
                    continue;
                }
                consecutive = 0;
                await WaitAsync(next, stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Планировщик регулярных покупок не смог обратиться к базе ({ErrorType}).", error.GetType().Name);
                await WaitAsync(clock.GetUtcNow().UtcDateTime.AddMinutes(1), stoppingToken);
            }
        }
    }

    private async Task WaitAsync(DateTime? due, CancellationToken token)
    {
        if (due is null)
        {
            await changes.Reader.ReadAsync(token);
            return;
        }

        // A relative timer can stop advancing during system sleep. Recheck UTC in memory
        // so a missed deadline is caught promptly without querying SQLite on every tick.
        var maximumDelay = TimeSpan.FromMinutes(1);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        var changed = changes.Reader.ReadAsync(wait.Token).AsTask();
        try
        {
            while (!changed.IsCompleted)
            {
                var remaining = due.Value - clock.GetUtcNow().UtcDateTime;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                var timer = Task.Delay(remaining < maximumDelay ? remaining : maximumDelay, clock, wait.Token);
                await Task.WhenAny(timer, changed);
            }
        }
        finally
        {
            await wait.CancelAsync();
        }
        token.ThrowIfCancellationRequested();
    }

    private async Task<DateTime?> RunNextAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<RecurringPurchaseOccurrenceProcessor>();
        var next = await processor.GetNextAsync(token);
        if (next is null || next.ReadyAt > clock.GetUtcNow().UtcDateTime)
        {
            return next?.ReadyAt;
        }

        OccurrenceResult result;
        try
        {
            result = await processor.ExecuteAsync(next, token);
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            // The failed operation rolled back; the retry uses a fresh context.
            await DeferOccurrenceAsync(next, error, token);
            return next.ReadyAt;
        }

        var purchase = result.Purchase;
        if (purchase is not null)
        {
            events.Queue(default(BudgetChange).AddCreation(purchase.Id, next.Due), default);
        }
        if (result.Processed)
        {
            events.QueueSynchronization(ServerSynchronization.RecurringPurchases);
        }
        if (purchase is not null && result.Notify)
        {
            notifications.Queue(purchase);
        }
        return next.ReadyAt;
    }

    private async Task DeferOccurrenceAsync(ScheduledRun run, Exception error, CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<RecurringPurchaseOccurrenceProcessor>();
        var retryAfter = await processor.DeferAsync(run, clock.GetUtcNow().UtcDateTime, token);
        if (retryAfter is null)
        {
            return;
        }

        logger.LogWarning("Регулярная покупка {ScheduleId} за {DueUtc:O} отложена до {RetryAfterUtc:O} ({ErrorType}).",
            run.Id, run.Due, retryAfter.Value, error.GetType().Name);
        events.QueueSynchronization(ServerSynchronization.RecurringPurchases);
    }
}
