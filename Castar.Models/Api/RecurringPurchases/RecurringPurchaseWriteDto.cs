using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record RecurringPurchaseWriteDto(PurchaseCreateDto Template,
    RecurringPurchaseFrequency Frequency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TimeZoneId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? UtcOffsetMinutes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ZoneRuleId = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SendTelegramNotification
    {
        get; init;
    }
}
