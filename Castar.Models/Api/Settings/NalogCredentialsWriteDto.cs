using System.Text.Json.Serialization;

namespace Castar.Api;

public sealed record NalogCredentialsWriteDto(
    [property: JsonRequired] string Inn,
    [property: JsonRequired] string Password);
