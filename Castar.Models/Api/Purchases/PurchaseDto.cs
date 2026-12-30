namespace Castar.Api;

public sealed record PurchaseDto(Guid Id, Guid UserId, string Name, decimal TotalSum, string? Currency,
    long MessageId, DateTime? AddedOn, string? RetailPlace, string? RetailPlaceAddress,
    IReadOnlyList<PurchaseItemDto> Items)
{
    public DateOnly? ReceiptDate
    {
        get; init;
    }
    public bool IsTechnical
    {
        get; init;
    }
    public DateTimeOffset? AddedOnUtc
    {
        get; init;
    }
    public DateOnly? RateDate
    {
        get; init;
    }
    public long? Revision
    {
        get; init;
    }
    public bool HasReceiptSource
    {
        get; init;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsFiscalReceipt
    {
        get; init;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CanMerge
    {
        get; init;
    }
    public bool SupportsCurrencyEdit
    {
        get; init;
    }
    public bool SupportsItemCurrencyEdit
    {
        get; init;
    }
    public PurchaseOwnerDto? Owner
    {
        get; init;
    }
    public bool IsEdited
    {
        get; init;
    }
    public bool ItemsDeferred
    {
        get; init;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PurchaseAmountDto>? AmountsByCurrency
    {
        get; init;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? HasUncategorizedItems
    {
        get; init;
    }
}
