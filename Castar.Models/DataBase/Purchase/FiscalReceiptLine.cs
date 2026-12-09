namespace Castar.Models.DataBase;

public sealed record FiscalReceiptLine(Guid Id, string Name, double Quantity, decimal Price, decimal Sum)
{
    public static FiscalReceiptLine Capture(Item item) => new(item.Id, item.Name, item.Quantity, item.Price, item.Sum);
}
