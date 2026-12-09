using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;

namespace Castar.Backend.Features.Purchases;

public sealed class PurchaseQueries
{
    private readonly CastarDbContext _db;

    public PurchaseQueries(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<Purchase>> ListAsync(
        DateTime start,
        DateTime finish,
        CancellationToken cancellationToken) => await _db.Purchases.Where(x => x.AddedOn >= start && x.AddedOn <= finish).WithDetails().ToListAsync(cancellationToken);
    public Task<Purchase?> FindManualByMessageAsync(
        Guid userId,
        long messageId,
        CancellationToken cancellationToken) => _db.Purchases.WithDetails().Where(x => x.TelegramOriginUserId == userId && EF.Property<long?>(x, CastarDbContext.MessageIdField) == messageId && x.RawData == null && EF.Property<byte[]?>(x, CastarDbContext.ReceiptKey) == null).OrderBy(x => x.CreatedOn).ThenBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
    public async Task<Purchase?> FindManualByMessageAsync(
        long telegramUserId,
        long messageId,
        CancellationToken cancellationToken = default)
    {
        var ownerId = await _db.Users.AsNoTracking()
            .Where(user => user.TelegramId == telegramUserId)
            .Select(user => (Guid?)user.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? throw new InvalidOperationException($"Пользователя с идентификатором {telegramUserId} нет в базе.");
        return await FindManualByMessageAsync(ownerId, messageId, cancellationToken);
    }

    public Task<Purchase?> FindWithItemsAsync(
        Guid id,
        CancellationToken cancellationToken) => _db.Purchases.AsNoTracking().WithItems().SingleOrDefaultAsync(purchase => purchase.Id == id, cancellationToken);
    public async Task<(bool Found, string? ReceiptSource, bool IsLegacy)> GetReceiptSourceAsync(
        Guid purchaseId,
        CancellationToken cancellationToken = default)
    {
        var purchase = await _db.Purchases.AsNoTracking()
            .Where(x => x.Id == purchaseId)
            .Select(x => new { x.ReceiptSource, x.RawData })
            .SingleOrDefaultAsync(cancellationToken);
        if (purchase is null)
        {
            return (false, null, false);
        }

        if (!string.IsNullOrWhiteSpace(purchase.ReceiptSource))
        {
            return (true, purchase.ReceiptSource, false);
        }

        var legacy = DecodeLegacySource(purchase.RawData);
        return (true, legacy, legacy is not null);
    }

    public Task<Purchase?> FindAsync(
        Guid id,
        CancellationToken cancellationToken = default) => _db.Purchases.AsNoTracking().SingleOrDefaultAsync(purchase => purchase.Id == id, cancellationToken);
}
