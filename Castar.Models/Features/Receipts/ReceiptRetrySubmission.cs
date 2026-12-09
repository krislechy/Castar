namespace Castar.Backend.Features.Receipts;

public sealed record ReceiptRetrySubmission(string ProviderId, string Source, Guid UserId, long TelegramUserId, long ChatId, int MessageId);
