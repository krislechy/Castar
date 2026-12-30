namespace Castar.Api;

public sealed record PurchaseWriteDto(string Name, string? RetailPlace, string? RetailPlaceAddress, DateTime AddedOn)
{
    public string? Currency
    {
        get; init;
    }
    public Guid? UserId
    {
        get; init;
    }
    public bool? IsTechnical
    {
        get; init;
    }
    public DateTimeOffset? AddedOnUtc
    {
        get; init;
    }
}
