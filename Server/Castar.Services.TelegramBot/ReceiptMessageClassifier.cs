using Castar.Services.Receipts;
using Telegram.Bot.Types;

namespace Castar.Services.TelegramBot;

internal static class ReceiptMessageClassifier
{
    internal static bool IsReceipt(Message message, IEnumerable<IReceiptProvider> providers)
    {
        return message.Photo is not null || message.Document is not null ||
            Lines(message.Text).Any(line => IsContent(line, providers));
    }

    internal static string[] Lines(string? text) =>
        (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static bool IsContent(string line, IEnumerable<IReceiptProvider> providers)
    {
        foreach (var provider in providers)
        {
            try
            {
                if (provider.CanHandle(line))
                {
                    return true;
                }
            }
            catch (NotImplementedException)
            {
                continue;
            }
        }
        return !line.Any(char.IsWhiteSpace) &&
            (line.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             line.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
    }
}
