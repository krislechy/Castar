using Castar.Backend.Features.Users;
using Castar.Extensions;
using Castar.Models.SettingsModel;
using Castar.Services.Receipts;
using System.Text;
using Telegram.Bot;

namespace Castar.Services.TelegramBot;

public static class TelegramNotificationDelivery
{
    public static string FormatReceipt(SettingsModel settings, string owner, Receipt receipt)
    {
        var text = new StringBuilder()
            .AppendLine($"{settings.TelegramBot.PurchaseCreateEmoji} {owner} добавил(а) покупку [{receipt.Name}]")
            .AppendLine($"{receipt.RetailPlace} / {receipt.RetailPlaceAddress}")
            .AppendLine($"Итого: {receipt.Total:F2} {receipt.Currency}");
        foreach (var item in receipt.Items)
        {
            text.AppendLine($"{settings.TelegramBot.ItemEmoji} {item.Name} × {item.Quantity} — {item.Total:F2} {receipt.Currency}");
        }
        return text.ToString();
    }

    public static string FormatManualAmount(decimal amount, string? currency) => currency is null
        ? amount.ToCurrency()
        : $"{amount:0.00##########################} {currency}";

    public static async Task NotifyUsersAsync(UserQueries userQueries, ITelegramBotClient bot, string text,
        CancellationToken cancellationToken, long? excludeTelegramId = null)
    {
        var users = await userQueries.ListAsync(hasTelegramId: true, cancellationToken: cancellationToken);
        var recipients = users.GroupBy(user => user.TelegramId)
            .Where(accounts => accounts.Key != excludeTelegramId && accounts.All(user => user.TelegramNotificationsEnabled));
        foreach (var recipient in recipients)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await SendTextAsync(bot, recipient.Key, text, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                CastarTelegramBotClient.LogError(ex);
            }
        }
    }

    internal static async Task SendTextAsync(ITelegramBotClient bot, long chatId, string text,
        CancellationToken cancellationToken, int? messageThreadId = null)
    {
        const int maxLength = 4096;
        while (text.Length > maxLength)
        {
            var splitAt = text.LastIndexOf('\n', maxLength - 1, maxLength);
            if (splitAt <= 0)
            {
                splitAt = char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength;
            }

            await bot.SendMessage(chatId, text[..splitAt], messageThreadId: messageThreadId, cancellationToken: cancellationToken);
            text = text[splitAt..].TrimStart('\n');
        }

        if (text.Length > 0)
        {
            await bot.SendMessage(chatId, text, messageThreadId: messageThreadId, cancellationToken: cancellationToken);
        }
    }
}
