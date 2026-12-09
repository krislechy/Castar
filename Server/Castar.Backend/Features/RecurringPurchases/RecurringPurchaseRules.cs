using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Models.DataBase;

namespace Castar.Backend.Features.RecurringPurchases;



public static class RecurringPurchaseRules
{
    public static bool ContainsForeignItemCurrency(PurchaseCreateDto template) => template.Items.Any(item => item.Currency is not null && item.Currency != template.Purchase.Currency);
    public static FeatureResult RecurringPurchaseConflict() => FeatureResults.Conflict(title: "Регулярная покупка уже изменилась", detail: "Обновите список и повторите действие.");
    public static void ResetRetry(RecurringPurchase row)
    {
        row.RetryCount = 0;
        row.RetryAfterUtc = null;
    }
}
