using System.Collections.Concurrent;
using Castar.Services.TelegramBot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Castar.Telegram.Tests;

internal static class TelegramDispatchChecks
{
    internal static async Task RunAsync()
    {
        await ReceiptsRunConcurrentlyAsync();
        await ConversationOrderIsPreservedAsync();
        await StopCancelsProcessingAsync();
    }

    private static async Task ReceiptsRunConcurrentlyAsync()
    {
        var started = new ConcurrentDictionary<string, TaskCompletionSource>();
        var release = Signal();
        await using (var dispatcher = new TelegramUpdateDispatcher(async (update, token) =>
        {
            var text = update.Message!.Text!;
            started.GetOrAdd(text, _ => Signal()).TrySetResult();
            if (text.StartsWith("https://"))
            {
                await release.Task.WaitAsync(token);
            }
        }, [], CancellationToken.None))
        {
            var first = started.GetOrAdd("https://receipt/first", _ => Signal());
            var second = started.GetOrAdd("https://receipt/second", _ => Signal());
            var info = started.GetOrAdd("/info", _ => Signal());
            dispatcher.Dispatch(Message(1, "https://receipt/first\nhttps://receipt/second"));
            dispatcher.Dispatch(Message(2, "/info"));
            await Ready(Task.WhenAll(first.Task, second.Task, info.Task));
            if (release.Task.IsCompleted)
            {
                throw new Exception("Receipts were released too early.");
            }

            release.SetResult();
        }
        Console.WriteLine("PASS two receipts from one message start concurrently; /info responds before either finishes");
    }

    private static async Task ConversationOrderIsPreservedAsync()
    {
        var firstCommand = Signal();
        var releaseCommand = Signal();
        var secondCommand = Signal();
        var bypassInfo = Signal();
        await using (var dispatcher = new TelegramUpdateDispatcher(async (update, token) =>
        {
            switch (update.Id)
            {
                case 1:
                    firstCommand.SetResult();
                    await releaseCommand.Task.WaitAsync(token);
                    break;
                case 2:
                    secondCommand.SetResult();
                    break;
                case 3:
                    bypassInfo.SetResult();
                    break;
            }
        }, [], CancellationToken.None))
        {
            dispatcher.Dispatch(Message(1, "/income"));
            dispatcher.Dispatch(Message(2, "salary"));
            dispatcher.Dispatch(Message(3, "/info"));
            await Ready(Task.WhenAll(firstCommand.Task, bypassInfo.Task));
            if (secondCommand.Task.IsCompleted)
            {
                throw new Exception("Conversation order was lost.");
            }

            releaseCommand.SetResult();
            await Ready(secondCommand.Task);
        }
        Console.WriteLine("PASS wizard messages retain order; informational commands bypass a blocked conversation");
    }

    private static async Task StopCancelsProcessingAsync()
    {
        var cancellationStarted = Signal();
        var cancelled = Signal();
        var cancellable = new TelegramUpdateDispatcher(async (_, token) =>
        {
            cancellationStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            finally { cancelled.TrySetResult(); }
        }, [], CancellationToken.None);
        cancellable.Dispatch(Message(1, "https://receipt/cancel"));
        await Ready(cancellationStarted.Task);
        await Ready(cancellable.DisposeAsync().AsTask());
        await Ready(cancelled.Task);
        Console.WriteLine("PASS stopping cancels and awaits in-flight receipt processing");
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static Update Message(int id, string text) => new()
    {
        Id = id,
        Message = new Message
        {
            Id = id,
            Text = text,
            Chat = new Chat { Id = 42, Type = ChatType.Private },
            From = new User { Id = 42, FirstName = "Test" }
        }
    };
    private static async Task Ready(Task task) => await task.WaitAsync(TimeSpan.FromSeconds(5));
}
