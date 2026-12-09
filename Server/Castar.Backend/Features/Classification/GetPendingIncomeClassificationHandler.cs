using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Incomes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Shared.FeatureResults;
using static Castar.Backend.Features.Classification.ClassificationRules;

namespace Castar.Backend.Features.Classification;

public sealed class GetPendingIncomeClassificationHandler
{
    private readonly CastarDbContext _db;
    private readonly IncomeClassification _classification;

    public GetPendingIncomeClassificationHandler(CastarDbContext db, IncomeClassification classification)
    {
        _db = db;
        _classification = classification;
    }

    public async Task<ClassificationBatch> HandleAsync(
        CancellationToken token,
        int limit = 100,
        bool includeCount = false,
        DateTimeOffset? startUtc = null,
        DateTimeOffset? endExclusiveUtc = null)
    {
        if (limit is < 1 or > ClassificationBatchLimit)
        {
            return new ClassificationBatch(Invalid($"Укажите от 1 до {ClassificationBatchLimit} доходов."));
        }

        if (!TryClassificationRange(startUtc, endExclusiveUtc, out var first, out var endExclusive))
        {
            return new ClassificationBatch(Invalid("Укажите допустимый период."));
        }

        if (includeCount)
        {
            await _db.Database.OpenConnectionAsync(token);
        }

        await using var snapshot = includeCount ? ((SqliteConnection)_db.Database.GetDbConnection()).BeginTransaction(deferred: true) : null;
        await using var transaction = snapshot is null ? null : await _db.Database.UseTransactionAsync(snapshot, token);
        var pending = await _classification.GetPendingClassificationAsync(limit, first, endExclusive, token);
        int? count = null;
        if (includeCount)
        {
            count = await _classification.CountPendingClassificationAsync(first, endExclusive, token);
        }

        return new ClassificationBatch(Ok(pending.Select(income => new IncomeClassificationWorkDto(income.IncomeId, income.Revision, income.Source, income.HasHistory, income.CategoryId))
            .ToArray()), count);
    }
}
