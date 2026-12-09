namespace Castar.Api;

public sealed record IncomeDto(Guid Id, Guid UserId, UserDto User, long MessageId, decimal Sum, string Source, DateTime AddedOn)
{
    public Guid? CategoryId
    {
        get; init;
    }
    public bool CategoryConfirmed
    {
        get; init;
    }
    public string? Currency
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
}
