namespace Castar.Api;

public sealed record ReceiptAuthenticationProfileDto(string Provider, bool SupportsAnonymous, bool SupportsCredentials,
    bool UseAnonymous, bool CredentialsConfigured, ReceiptCredentialFieldDto[] Fields);
