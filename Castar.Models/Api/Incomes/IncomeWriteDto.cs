namespace Castar.Api;

public sealed record IncomeWriteDto(Guid UserId, decimal Sum, string Source, DateTime AddedOn)
{
    public CategorySelectionDto? Category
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
}
