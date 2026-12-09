namespace Castar.Api;

public sealed record RecurringPurchaseDto(Guid Id, RecurringPurchaseWriteDto Schedule,
    DateTimeOffset? NextRunUtc, bool IsPaused, long Revision)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? RetryAfterUtc
    {
        get; init;
    }
}
