using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;

namespace Castar.Backend.Features.Incomes;

internal static class IncomeCategoryHistory
{
    internal static async Task ConfirmCategoryAsync(
        CastarDbContext _db,
        Income income,
        Guid? categoryId,
        CancellationToken token)
    {
        income.CategoryId = categoryId;
        var key = CategoryKey(income.Source);
        if (categoryId is null)
        {
            income.CategoryState = IncomeCategoryState.Pending;
            await _db.IncomeCategoryHistory.Where(entry => entry.Key == key).ExecuteDeleteAsync(token);
            return;
        }

        income.CategoryState = IncomeCategoryState.Confirmed;
        await _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "IncomeCategoryHistory" ("Key", "CategoryId") VALUES ({key}, {categoryId})
            ON CONFLICT ("Key") DO UPDATE SET "CategoryId" = excluded."CategoryId"
            """, token);
    }

    internal static bool UpdateSource(Income income, string source)
    {
        var changed = Castar.Backend.Features.Shared.CategoryKeys.NormalizeCategoryKeyPart(source) != Castar.Backend.Features.Shared.CategoryKeys.NormalizeCategoryKeyPart(income.Source);
        income.Source = source;
        if (changed && income.CategoryState == IncomeCategoryState.Automatic)
        {
            income.CategoryId = null;
            income.CategoryState = IncomeCategoryState.Pending;
        }

        return changed;
    }

    internal static string CategoryKey(string source) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Castar.Backend.Features.Shared.CategoryKeys.NormalizeCategoryKeyPart(source))));
}
