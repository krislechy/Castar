using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Incomes;

public sealed class IncomeQueries
{
    private readonly CastarDbContext _db;

    public IncomeQueries(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<IncomeListEntry>> ListAsync(
        DateTime start,
        DateTime finish,
        CancellationToken cancellationToken) => await _db.Incomes.AsNoTracking().Where(income => income.AddedOn >= start && income.AddedOn <= finish).Select(income => new IncomeListEntry(income, new IncomeOwner(income.User.Id, income.User.TelegramId, income.User.Name, income.User.Sex, income.User.ColorRaw, income.User.TelegramNotificationsEnabled, income.User.ImageRaw != null && income.User.ImageRaw.Length != 0))).ToListAsync(cancellationToken);
    public async Task<IReadOnlyList<Income>> ListByMessageAsync(
        Guid userId,
        long messageId,
        CancellationToken cancellationToken)
    {
        return await ByMessage(_db, userId, messageId)
            .AsNoTracking()
            .OrderBy(x => EF.Property<int?>(x, CastarDbContext.LineNumber))
            .ThenBy(x => x.CreatedOn)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    private static IQueryable<Income> ByMessage(
        CastarDbContext db,
        Guid userId,
        long messageId) => db.Incomes.Where(x => x.UserId == userId && EF.Property<long?>(x, CastarDbContext.MessageIdField) == messageId);
    public async Task<IReadOnlyList<Income>> ListByMessageAsync(
        long telegramUserId,
        long messageId,
        CancellationToken cancellationToken = default)
    {
        var ownerId = await _db.Users.AsNoTracking()
            .Where(user => user.TelegramId == telegramUserId)
            .Select(user => (Guid?)user.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? throw new InvalidOperationException($"Пользователя с идентификатором {telegramUserId} нет в базе.");
        return await ListByMessageAsync(ownerId, messageId, cancellationToken);
    }

    public Task<Income?> FindAsync(
        Guid id,
        CancellationToken cancellationToken = default) => _db.Incomes.AsNoTracking().SingleOrDefaultAsync(income => income.Id == id, cancellationToken);
}
