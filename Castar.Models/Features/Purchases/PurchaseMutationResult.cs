namespace Castar.Backend.Features.Purchases;

public enum PurchaseMutationResult
{
    Applied,
    NotFound,
    Conflict,
    InvalidCurrency,
    FiscalCurrency,
    FiscalItemAddition,
    FiscalItemDeletion,
    FiscalItemAmounts,
    ItemCurrencyInUse,
    UnsupportedItemCurrency,
    InvalidOwner,
    Unchanged
}
