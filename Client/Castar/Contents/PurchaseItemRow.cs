using Castar.Api;
using Castar.Compontents;
using System;

namespace Castar.Contents;

internal sealed record PurchaseItemRow(Guid PurchaseId, PurchaseItemDto Source, string? Currency, long? Revision,
    bool SupportsCurrencyEdit, bool IsFiscalReceipt, MoneyAmountDisplay Price, MoneyAmountDisplay Sum,
    decimal? SelectionTotal, string? SelectionCurrency)
{
    public Guid Id => Source.Id;
    public bool CanDelete => Revision.HasValue && !IsFiscalReceipt;
    public string? DeleteItemRestriction => IsFiscalReceipt ? "Состав фискального чека фиксирован. Удалять товары из него нельзя." : null;
    public string Name => Source.Name;
    public double Quantity => Source.Quantity;
    public bool IsEdited => Source.IsEdited;
    public bool HasCategory => Source.BudgetCategoryId.HasValue;
    public string CategoryLabel => HasCategory ? Source.BudgetCategoryName ?? "Категория" : "Без категории";
    public string? CategoryIconKey => Source.BudgetCategoryIconKey;
}
