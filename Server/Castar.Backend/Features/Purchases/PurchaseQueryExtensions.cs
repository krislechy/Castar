using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Purchases;

internal static class PurchaseQueryExtensions
{
    internal static IQueryable<Purchase> WithDetails(this IQueryable<Purchase> purchases)
    {
        return purchases.AsNoTrackingWithIdentityResolution().Include(purchase => purchase.User).WithItems();
    }

    internal static IQueryable<Purchase> WithItems(this IQueryable<Purchase> purchases)
    {
        return purchases.Include(purchase => purchase.Adjustment)
            .Include(purchase => purchase.Items.OrderBy(item => EF.Property<int?>(item, CastarDbContext.LineNumber))
                .ThenBy(item => item.CreatedOn).ThenBy(item => item.Id));
    }
}
