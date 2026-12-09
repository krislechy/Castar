using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record BudgetEventDto(string Kind, bool Created)
{
    public int CreatedCount
    {
        get; init;
    }
    public Guid? EntityId
    {
        get; init;
    }
    public DateTime? AddedOn
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? AddedOnUtc
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? AffectedFromUtc
    {
        get; init;
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BudgetOperationPreviewDto? Preview
    {
        get; init;
    }
}
