using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using static Castar.Backend.Features.Shared.CategoryKeys;

namespace Castar.Backend.Features.Purchases;

internal static class PurchaseCategoryHistory
{
    internal static void ResetAutomaticCategory(Item item)
    {
        if (item.CategoryState == ItemCategoryState.Automatic)
        {
            item.CategoryState = ItemCategoryState.Pending;
            item.BudgetCategoryId = null;
        }
    }

    internal static async Task<Dictionary<string, Guid?>> ReadCategoryHistoryAsync(
        CastarDbContext _db,
        IEnumerable<string> keys,
        CancellationToken token)
    {
        var values = keys.Distinct().ToArray();
        return values.Length == 0 ? [] : await _db.ItemCategoryHistory.AsNoTracking()
            .Where(entry => entry.BudgetCategoryId != null && values.Contains(entry.Key))
            .ToDictionaryAsync(entry => entry.Key, entry => entry.BudgetCategoryId, token);
    }

    internal static async Task ConfirmCategoryAsync(
        CastarDbContext _db,
        Purchase purchase,
        Item item,
        Guid? categoryId,
        CancellationToken token)
    {
        item.BudgetCategoryId = categoryId;
        var key = CategoryKey(item.Name, purchase.RetailPlace);
        if (!categoryId.HasValue)
        {
            item.CategoryState = ItemCategoryState.Pending;
            await _db.ItemCategoryHistory.Where(entry => entry.Key == key).ExecuteDeleteAsync(token);
            return;
        }

        item.CategoryState = ItemCategoryState.Confirmed;
        await _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ItemCategoryHistory" ("Key", "BudgetCategoryId") VALUES ({key}, {categoryId})
            ON CONFLICT ("Key") DO UPDATE SET "BudgetCategoryId" = excluded."BudgetCategoryId"
            """, token);
    }

    internal static string CategoryKey(string name, string? merchant)
    {
        // JSON strings form an unambiguous pair even if a product name contains a separator character.
        var pair = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new[] { NormalizeCategoryKeyPart(name), NormalizeCategoryKeyPart(merchant) });
        return Convert.ToHexString(SHA256.HashData(pair));
    }
}
