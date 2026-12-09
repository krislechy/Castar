namespace Castar.Services.Receipts;

public interface IReceiptProvider
{
    string Id
    {
        get;
    }

    ReceiptProviderAuthentication Authentication => ReceiptProviderAuthentication.AnonymousOnly;

    void ConfigureAuthentication(ReceiptAuthenticationSettings settings)
    {
        if (!settings.UseAnonymous)
        {
            throw new NotImplementedException();
        }
    }

    bool CanHandle(string query);

    Task<Receipt> GetReceiptAsync(string query, CancellationToken cancellationToken);

    string GetReceiptIdentity(ReceiptIdentitySource source);
}
