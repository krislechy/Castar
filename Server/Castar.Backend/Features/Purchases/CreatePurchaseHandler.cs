using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;
using static Castar.Backend.Features.Purchases.PurchaseCategoryHistory;

namespace Castar.Backend.Features.Purchases;

public sealed class CreatePurchaseHandler
{
    private readonly CastarDbContext _db;

    public CreatePurchaseHandler(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<Purchase> AddAsync(
        Purchase purchase,
        CancellationToken cancellationToken = default,
        long? telegramUserId = null)
    {
        if (telegramUserId is { } telegramId)
        {
            var owner = await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(user => user.TelegramId == telegramId, cancellationToken) ?? throw new InvalidOperationException($"Пользователя с идентификатором {telegramId} нет в базе.");
            purchase.UserId = owner.Id;
            purchase.AddedOn ??= DateTime.UtcNow;
            purchase.IsManual = true;
        }

        purchase.RecalculateManualTotals();
        await using var transaction = purchase.Items.Any(item => item.CategoryState == ItemCategoryState.Confirmed) && _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        TrackNewPurchase(_db, purchase);
        foreach (var item in purchase.Items.Where(item => item.CategoryState == ItemCategoryState.Confirmed))
        {
            await ConfirmCategoryAsync(_db, purchase, item, item.BudgetCategoryId, cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return purchase;
    }
}
