namespace Castar.Services.Receipts;

public sealed record ReceiptItem(string Name, decimal Quantity, decimal UnitPrice, decimal Total);
