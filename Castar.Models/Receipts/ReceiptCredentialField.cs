namespace Castar.Services.Receipts;

public sealed record ReceiptCredentialField(string Key, string Label, bool Required, bool Secret);
