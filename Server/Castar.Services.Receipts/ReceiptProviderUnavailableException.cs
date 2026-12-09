using System.Net;

namespace Castar.Services.Receipts;

public sealed class ReceiptProviderUnavailableException(HttpStatusCode statusCode, DateTime? retryAfterUtc)
    : HttpRequestException("Поставщик чеков временно недоступен.", null, statusCode)
{
    public DateTime? RetryAfterUtc { get; } = retryAfterUtc;
}
