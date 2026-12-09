namespace Castar.Services.Receipts;

public sealed record NalogTicketIdentity(string? FiscalDriveNumber, int FiscalDocumentNumber, long FiscalSign,
            string? TicketId) : ReceiptIdentitySource;
