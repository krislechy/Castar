namespace Castar.Services.TelegramBot;



public interface IReceiptImportQueue
{
    Task<bool> ContainsAsync(string providerId, string source, CancellationToken cancellationToken);
    Task<DateTime?> GetNextAttemptUtcAsync(string providerId, string source, CancellationToken cancellationToken) =>
        Task.FromResult<DateTime?>(null);
    Task<bool> EnqueueAsync(ReceiptRetryRequest request, DateTime? retryAfterUtc, CancellationToken cancellationToken);
    Task SetAcknowledgementAsync(string providerId, string source, int messageId, CancellationToken cancellationToken);
}
