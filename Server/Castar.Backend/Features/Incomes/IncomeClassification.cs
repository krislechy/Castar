using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Incomes.IncomeCategoryHistory;

namespace Castar.Backend.Features.Incomes;

public sealed class IncomeClassification
{
    private readonly CastarDbContext _db;

    public IncomeClassification(CastarDbContext db)
    {
        _db = db;
    }

    public Task<int> CountUncategorizedAsync(
        DateTime? first,
        DateTime? endExclusive,
        CancellationToken token) => IncomesInPeriod(first, endExclusive).CountAsync(income => income.CategoryId == null, token);
    public Task<int> CountPendingClassificationAsync(
        DateTime? first,
        DateTime? endExclusive,
        CancellationToken token) => IncomesAwaitingClassification(first, endExclusive).CountAsync(token);
    public async Task<(int QueuedCount, int PendingCount)> QueueUncategorizedAsync(
        DateTime? first,
        DateTime? endExclusive,
        CancellationToken token)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(token);
        var queued = await IncomesInPeriod(first, endExclusive)
            .Where(income => income.CategoryId == null && income.CategoryState != IncomeCategoryState.Pending)
            .ExecuteUpdateAsync(update => update.SetProperty(income => income.CategoryState, IncomeCategoryState.Pending), token);
        var pending = await CountPendingClassificationAsync(first, endExclusive, token);
        await transaction.CommitAsync(token);
        return (queued, pending);
    }

    public async Task<IReadOnlyList<PendingIncomeClassification>> GetPendingClassificationAsync(
        int limit,
        DateTime? first,
        DateTime? endExclusive,
        CancellationToken token)
    {
        var pending = await IncomesAwaitingClassification(first, endExclusive)
            .AsNoTracking()
            .OrderBy(income => income.CreatedOn)
            .ThenBy(income => income.Id)
            .Select(income => new { income.Id, income.CategoryRevision, income.Source })
            .Take(limit)
            .ToArrayAsync(token);
        var keyed = pending.Select(income => new { Income = income, Key = CategoryKey(income.Source) }).ToArray();
        var keys = keyed.Select(entry => entry.Key).Distinct().ToArray();
        var history = keys.Length == 0 ? new Dictionary<string, Guid?>() : await _db.IncomeCategoryHistory.AsNoTracking()
            .Where(entry => entry.CategoryId != null && keys.Contains(entry.Key))
            .ToDictionaryAsync(entry => entry.Key, entry => entry.CategoryId, token);
        return keyed.Select(entry =>
        {
            var found = history.TryGetValue(entry.Key, out var category);
            return new PendingIncomeClassification(entry.Income.Id, entry.Income.CategoryRevision, entry.Income.Source, found, category);
        })
            .ToArray();
    }

    public async Task<IncomeClassificationResult> ApplyClassificationAsync(
        Guid id,
        long revision,
        Guid? categoryId,
        CancellationToken token)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(token);
        var income = await _db.Incomes.SingleOrDefaultAsync(income => income.Id == id, token);
        if (income is null)
        {
            return IncomeClassificationResult.NotFound;
        }

        if (income.CategoryRevision != revision)
        {
            return IncomeClassificationResult.Conflict;
        }

        if (income.CategoryState != IncomeCategoryState.Pending && !(income.CategoryState == IncomeCategoryState.Confirmed && income.CategoryId is null))
        {
            return IncomeClassificationResult.Unchanged;
        }

        var key = CategoryKey(income.Source);
        var remembered = await _db.IncomeCategoryHistory.AsNoTracking()
            .Where(entry => entry.Key == key)
            .Select(entry => entry.CategoryId)
            .SingleOrDefaultAsync(token);
        income.CategoryId = remembered ?? categoryId;
        income.CategoryState = IncomeCategoryState.Automatic;
        income.CategoryRevision = checked(income.CategoryRevision + 1);
        await _db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return IncomeClassificationResult.Applied;
    }

    private IQueryable<Income> IncomesInPeriod(
        DateTime? first,
        DateTime? endExclusive) => first is { } from && endExclusive is { } to ? _db.Incomes.Where(income => income.AddedOn >= from && income.AddedOn < to) : _db.Incomes;
    private IQueryable<Income> IncomesAwaitingClassification(
        DateTime? first,
        DateTime? endExclusive) => IncomesInPeriod(first, endExclusive).Where(income => income.CategoryState == IncomeCategoryState.Pending || (income.CategoryState == IncomeCategoryState.Confirmed && income.CategoryId == null));
}
