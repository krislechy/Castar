namespace Castar.Api;

public sealed record ServerSynchronizationDto(string Kind, long? Revision = null);
