namespace Castar.Server;

internal sealed record ApiKeyInfo(Guid Id, string Label, string Suffix, bool CanCopy);
