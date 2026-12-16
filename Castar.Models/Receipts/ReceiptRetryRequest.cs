namespace Castar.Services.TelegramBot;

public sealed record ReceiptRetryRequest(string Source, Guid UserId,
    long TelegramUserId, long ChatId, int MessageId);
