using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record BudgetOperationPreviewDto(Guid UserId, string Author, string Title, decimal Amount,
    string? Currency, bool HasAvatar)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PurchaseAmountDto>? AmountsByCurrency
    {
        get; init;
    }
}
