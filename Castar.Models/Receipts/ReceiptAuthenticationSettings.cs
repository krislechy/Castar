using System.Collections.Frozen;

namespace Castar.Services.Receipts;

public sealed class ReceiptAuthenticationSettings(bool useAnonymous, IReadOnlyDictionary<string, string>? values)
{
    public bool UseAnonymous { get; } = useAnonymous;
    public IReadOnlyDictionary<string, string> Values
    {
        get;
    } = !useAnonymous && values is not null
        ? values.ToFrozenDictionary(StringComparer.Ordinal)
        : FrozenDictionary<string, string>.Empty;
}
