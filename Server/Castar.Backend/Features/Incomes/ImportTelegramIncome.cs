using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Incomes.IncomeCategoryHistory;

namespace Castar.Backend.Features.Incomes;

public sealed class ImportTelegramIncome
{
    private readonly CastarDbContext _db;
    private readonly IncomeWriteCommitted? _publish;

    public ImportTelegramIncome(CastarDbContext db, IncomeWriteCommitted? publish = null)
    {
        _db = db;
        _publish = publish;
    }

    public async Task SaveMessageIncomesAsync(
        long telegramUserId,
        long messageId,
        IReadOnlyList<Income> incomes,
        CancellationToken cancellationToken)
    {
        var owner = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(user => user.TelegramId == telegramUserId, cancellationToken) ?? throw new InvalidOperationException($"Пользователя с идентификатором {telegramUserId} нет в базе.");
        var userId = owner.Id;
        var now = DateTime.UtcNow;
        foreach (var income in incomes)
        {
            if (income.AddedOn == default)
            {
                income.AddedOn = now;
            }

            CreateIncomeHandler.RoundLegacyAmount(income);
        }

        await using var transaction = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        var existing = await ByMessage(_db, userId, messageId).ToDictionaryAsync(x => x.Id, cancellationToken);
        var created = new List<Income>();
        for (var index = 0; index < incomes.Count; index++)
        {
            var income = incomes[index];
            if (income.Id == Guid.Empty)
            {
                income.UserId = userId;
                income.MessageId = messageId;
                income.CategoryState = IncomeCategoryState.Pending;
                _db.Entry(income).State = EntityState.Added;
                _db.Entry(income).Property<int?>(CastarDbContext.LineNumber).CurrentValue = index;
                created.Add(income);
            }
            else if (existing.Remove(income.Id, out var current))
            {
                if (UpdateSource(current, income.Source))
                {
                    current.CategoryRevision = checked(current.CategoryRevision + 1);
                }

                current.Sum = income.Sum;
                current.Currency = income.Currency ?? current.Currency;
                _db.Entry(current).Property<int?>(CastarDbContext.LineNumber).CurrentValue = index;
            }
            else
            {
                throw new InvalidOperationException("Начисление больше не принадлежит этому сообщению.");
            }
        }

        _db.Incomes.RemoveRange(existing.Values);
        var affectedFrom = _db.ChangeTracker.Entries<Income>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Min(entry => (DateTime?)entry.Entity.AddedOn);
        var changes = await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            if (changes > 0)
            {
                _publish?.Invoke(created, affectedFrom);
            }
        }
    }

    private static IQueryable<Income> ByMessage(
        CastarDbContext db,
        Guid userId,
        long messageId) => db.Incomes.Where(x => x.UserId == userId && EF.Property<long?>(x, CastarDbContext.MessageIdField) == messageId);
}
