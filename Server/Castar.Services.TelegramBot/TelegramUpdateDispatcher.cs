using Castar.Services.Receipts;
using Castar.Services.TelegramBot.Commands;
using Telegram.Bot.Types;

namespace Castar.Services.TelegramBot;

/// <summary>Independent receipts run concurrently; conversational edits retain their incoming order.</summary>
internal sealed class TelegramUpdateDispatcher : IAsyncDisposable
{
    private readonly Func<Update, CancellationToken, Task> handle;
    private readonly IReceiptProvider[] providers;
    private readonly CancellationTokenSource stopping;
    private readonly SemaphoreSlim receiptSlots = new(4);
    private readonly object gate = new();
    private readonly HashSet<Task> running = [];
    private readonly Dictionary<(long Chat, long User, int? Thread), Task> conversations = [];

    internal TelegramUpdateDispatcher(Func<Update, CancellationToken, Task> handle,
        IEnumerable<IReceiptProvider> providers, CancellationToken token)
    {
        this.handle = handle;
        this.providers = providers.ToArray();
        stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
    }

    internal void Dispatch(Update update)
    {
        var message = update.Message ?? update.EditedMessage;
        var receipt = message is not null && ReceiptMessageClassifier.IsReceipt(message, providers);
        var lines = ReceiptMessageClassifier.Lines(message?.Text);
        if (receipt && message!.Photo is null && message.Document is null && lines.Length > 1 &&
            lines.All(line => ReceiptMessageClassifier.IsContent(line, providers)))
        {
            foreach (var line in lines.Distinct(StringComparer.Ordinal))
            {
                var copy = new Message
                {
                    Id = message.Id,
                    Chat = message.Chat,
                    From = message.From,
                    Text = line,
                    MessageThreadId = message.MessageThreadId,
                    ReplyToMessage = message.ReplyToMessage
                };
                Queue(update.Message is not null
                    ? new Update { Id = update.Id, Message = copy }
                    : new Update { Id = update.Id, EditedMessage = copy }, true);
            }
            return;
        }
        Queue(update, receipt);
    }

    private void Queue(Update update, bool receipt)
    {
        stopping.Token.ThrowIfCancellationRequested();
        var message = update.Message ?? update.EditedMessage ?? update.CallbackQuery?.Message;
        var user = update.CallbackQuery?.From ?? message?.From;
        var key = (message?.Chat.Id ?? 0, user?.Id ?? 0, message?.MessageThreadId);
        var command = BotMenu.CommandName(BotMenu.FirstWord(message?.Text?.Trim() ?? string.Empty));
        var ordered = !receipt && command is not ("/" + BotMenu.Info or "/" + BotMenu.Me);
        lock (gate)
        {
            var previous = ordered ? conversations.GetValueOrDefault(key, Task.CompletedTask) : Task.CompletedTask;
            var task = RunAsync(update, receipt, previous);
            running.Add(task);
            if (ordered)
            {
                conversations[key] = task;
            }
            _ = task.ContinueWith(completed =>
            {
                lock (gate)
                {
                    running.Remove(completed);
                    if (ordered && conversations.GetValueOrDefault(key) == completed)
                    {
                        conversations.Remove(key);
                    }
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task RunAsync(Update update, bool receipt, Task previous)
    {
        await Task.Yield();
        var entered = false;
        try
        {
            await previous;
            if (receipt)
            {
                await receiptSlots.WaitAsync(stopping.Token);
                entered = true;
            }
            await handle(update, stopping.Token);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error)
        {
            CastarTelegramBotClient.LogError(error);
        }
        finally
        {
            if (entered)
            {
                receiptSlots.Release();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        Task[] pending;
        lock (gate)
        {
            pending = running.ToArray();
        }
        await Task.WhenAll(pending);
        receiptSlots.Dispose();
        stopping.Dispose();
    }
}
