namespace Castar.Telegram.Tests;

internal static class Program
{
    private static async Task Main()
    {
        await TelegramStartupChecks.RunAsync();
        await TelegramDispatchChecks.RunAsync();
        await QueueConcurrency.RunAsync();
        await NalogConcurrency.RunAsync();
    }
}
