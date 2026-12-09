using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Purchases;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Shared.FeatureResults;
using static Castar.Backend.Features.Classification.ClassificationRules;

namespace Castar.Backend.Features.Classification;

public sealed class GetPendingPurchaseClassificationHandler
{
    private readonly CastarDbContext _db;
    private readonly PurchaseClassification _classification;

    public GetPendingPurchaseClassificationHandler(CastarDbContext db, PurchaseClassification classification)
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
            return new ClassificationBatch(Invalid($"Укажите от 1 до {ClassificationBatchLimit} товаров."));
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
        var pending = await _classification.GetPendingClassificationAsync(limit, token, first, endExclusive);
        int? count = null;
        if (includeCount)
        {
            count = await _classification.CountPendingItemsAsync(first, endExclusive, token);
        }

        return new ClassificationBatch(Ok(pending.Select(purchase => new PurchaseClassificationWorkDto(purchase.PurchaseId, purchase.Revision, purchase.Merchant, purchase.Items.Select(item => new PurchaseClassificationItemDto(item.ItemId, item.Name, item.HasHistory, item.CategoryId))
            .ToArray())
        {
            PurchaseName = string.IsNullOrWhiteSpace(purchase.Merchant) ? purchase.PurchaseName : null
        })
            .ToArray()), count);
    }
}
