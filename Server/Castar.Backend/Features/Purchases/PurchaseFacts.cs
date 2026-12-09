using Castar.Models.DataBase;

namespace Castar.Backend.Features.Purchases;

public static class PurchaseFacts
{
    public static bool HasReceiptSource(Purchase purchase) => PurchaseAggregate.HasReceiptSource(purchase);
    public static bool IsFiscalReceipt(Purchase purchase) => PurchaseAggregate.IsFiscalReceipt(purchase);
}
