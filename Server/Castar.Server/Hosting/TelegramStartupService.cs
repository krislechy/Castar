using Castar.Services.TelegramBot;

namespace Castar.Server;

internal sealed class TelegramStartupService : BackgroundService
{
    private readonly IHostApplicationLifetime lifetime;
    private readonly ServerActivationState activation;
    private readonly Func<ICastarTelegramBotClient> startPolling;
    private readonly ILogger<TelegramStartupService> logger;

    public TelegramStartupService(IHostApplicationLifetime lifetime, ServerActivationState activation,
        Func<ICastarTelegramBotClient> startPolling, ILogger<TelegramStartupService> logger)
    {
        this.lifetime = lifetime;
        this.activation = activation;
        this.startPolling = startPolling;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());

        try
        {
            await started.Task.WaitAsync(stoppingToken);
            await activation.WaitUntilReadyAsync(stoppingToken);
            startPolling();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error)
        {
            logger.LogError("Could not initialize the Telegram service ({ErrorType}).", error.GetType().Name);
        }
    }
}
