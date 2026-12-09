using Castar.Backend.Features.Purchases;
using Castar.Backend.Features.Incomes;
using Castar.Backend.Features.Users;
using Castar.Models.SettingsModel;
using Castar.Services.Receipts;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Castar.Services.TelegramBot.Commands;

public sealed partial class CommandHandler
{
    private readonly SettingsModel settings;
    private readonly PurchaseQueries purchaseQueries;
    private readonly CreatePurchaseHandler createPurchase;
    private readonly UpdatePurchaseHandler updatePurchase;
    private readonly DeletePurchaseHandler deletePurchase;
    private readonly ImportTelegramPurchase receiptImport;
    private readonly IncomeQueries incomeQueries;
    private readonly ImportTelegramIncome incomeImport;
    private readonly UserQueries userQueries;
    private readonly IReceiptProvider[] providers;
    private readonly IReceiptImportQueue? receiptQueue;

    public CommandHandler(SettingsModel settings, PurchaseQueries purchaseQueries,
        CreatePurchaseHandler createPurchase, UpdatePurchaseHandler updatePurchase,
        DeletePurchaseHandler deletePurchase, ImportTelegramPurchase receiptImport,
        IncomeQueries incomeQueries, ImportTelegramIncome incomeImport, UserQueries userQueries,
        IEnumerable<IReceiptProvider> receiptProviders, IReceiptImportQueue? receiptQueue = null)
    {
        this.settings = settings;
        this.purchaseQueries = purchaseQueries;
        this.createPurchase = createPurchase;
        this.updatePurchase = updatePurchase;
        this.deletePurchase = deletePurchase;
        this.receiptImport = receiptImport;
        this.incomeQueries = incomeQueries;
        this.incomeImport = incomeImport;
        this.userQueries = userQueries;
        providers = receiptProviders.ToArray();
        this.receiptQueue = receiptQueue;
    }

    internal async Task HandleAsync(ITelegramBotClient bot, Message message, bool edited, CancellationToken cancellationToken,
        string? botUsername = null)
    {
        if (message is not { From: { IsBot: false } sender, Chat.Type: ChatType.Private }
            || (message.Text is null && message.Photo is null && message.Document is null))
        {
            return;
        }

        var sourceLines = message.Text?.Split(["\r\n", "\n"], StringSplitOptions.None)
            .Where(line => !string.IsNullOrWhiteSpace(line)).ToArray() ?? [];
        var lines = sourceLines.Select(line => BotMenu.NormalizePrivateCommand(line.Trim(), botUsername)).ToArray();
        if (lines.Length == 1 && lines[0].Equals("/" + BotMenu.Me, StringComparison.OrdinalIgnoreCase))
        {
            await ReplyAsync(bot, message, $"{sender.Username ?? sender.FirstName}: {sender.Id}", cancellationToken);
            return;
        }

        var user = await userQueries.FindByTelegramIdAsync(sender.Id, cancellationToken);
        if (user is null)
        {
            await ReplyAsync(bot, message, $"Пользователь с Telegram ID {sender.Id} не зарегистрирован.", cancellationToken);
            return;
        }

        if (message.Photo is not null || message.Document is not null || lines.Any(IsReceiptContent))
        {
            await ImportReceiptsAsync(bot, message, user, sourceLines, cancellationToken);
            return;
        }

        try
        {
            var firstWord = lines.FirstOrDefault()?.Split(' ', '\t')[0];
            var result = string.Equals(firstWord, "/" + BotMenu.Income, StringComparison.OrdinalIgnoreCase)
                ? await SaveIncomesAsync(message, user, lines, edited, cancellationToken)
                : await SaveManualPurchaseAsync(bot, message, user, lines, edited, cancellationToken);

            if (!string.IsNullOrEmpty(result))
            {
                await NotifyUsersAsync(bot, result, cancellationToken);
            }
        }
        catch (FormatException ex)
        {
            await ReplyAsync(bot, message, ex.Message, cancellationToken);
        }
    }

    private bool IsReceiptContent(string line) => ReceiptMessageClassifier.IsContent(line, providers);

    private Task NotifyUsersAsync(ITelegramBotClient bot, string text, CancellationToken cancellationToken,
        long? excludeTelegramId = null) =>
        TelegramNotificationDelivery.NotifyUsersAsync(userQueries, bot, text, cancellationToken, excludeTelegramId);

    private static Task ReplyAsync(ITelegramBotClient bot, Message message, string text, CancellationToken cancellationToken) =>
        TelegramNotificationDelivery.SendTextAsync(bot, message.Chat.Id, text, cancellationToken, message.MessageThreadId);
}
