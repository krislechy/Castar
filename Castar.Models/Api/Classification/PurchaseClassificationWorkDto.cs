using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record PurchaseClassificationWorkDto(Guid PurchaseId, long Revision, string Merchant,
    IReadOnlyList<PurchaseClassificationItemDto> Items)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PurchaseName
    {
        get; init;
    }
}
