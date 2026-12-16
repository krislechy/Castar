namespace Castar.Services.TelegramBot;

public sealed record ReceiptSubmissionResult(bool Queued, string? Key = null, string? Error = null);
