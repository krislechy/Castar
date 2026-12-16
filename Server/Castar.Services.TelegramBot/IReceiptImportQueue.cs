namespace Castar.Services.TelegramBot;



public interface IReceiptImportQueue
{
    Task<ReceiptSubmissionResult> SubmitAsync(ReceiptRetryRequest request, CancellationToken cancellationToken);
}
