using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record ReceiptAuthenticationWriteDto([property: JsonRequired] bool UseAnonymous,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? Values = null);
