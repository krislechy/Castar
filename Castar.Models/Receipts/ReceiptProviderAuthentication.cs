namespace Castar.Services.Receipts;

public sealed record ReceiptProviderAuthentication(bool SupportsAnonymous, bool SupportsCredentials,
    IReadOnlyList<ReceiptCredentialField> Fields)
{
    public static ReceiptProviderAuthentication AnonymousOnly { get; } = new(true, false, []);
}
