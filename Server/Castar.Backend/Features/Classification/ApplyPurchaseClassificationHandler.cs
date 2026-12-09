using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Castar.Backend.Features.Purchases;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Purchases.PurchaseModel;
using static Castar.Backend.Features.Shared.FeatureResults;
using static Castar.Backend.Features.Classification.ClassificationRules;

namespace Castar.Backend.Features.Classification;

public sealed class ApplyPurchaseClassificationHandler
{
    private readonly CastarDbContext _db;
    private readonly PurchaseClassification _classification;
    private readonly IBudgetEvents _events;

    public ApplyPurchaseClassificationHandler(
        CastarDbContext db,
        PurchaseClassification classification,
        IBudgetEvents events)
    {
        _db = db;
        _classification = classification;
        _events = events;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid purchaseId,
        long revision,
        PurchaseClassificationWriteDto input,
        CancellationToken token,
        bool reclassify = false)
    {
        if (revision < 0)
        {
            return Invalid("Укажите версию покупки.");
        }

        var limit = reclassify ? PurchaseReclassificationLimit : ClassificationBatchLimit;
        if (input.Items is { } items && items.Count > limit)
        {
            return Invalid($"Укажите не более {limit} товаров.");
        }

        if (input.Items is not { Count: > 0 } || input.Items.Any(item => item is null || item.ItemId == Guid.Empty) || input.Items.Select(item => item.ItemId)
            .Distinct()
            .Count() != input.Items.Count)
        {
            return Invalid("Укажите уникальные товары покупки.");
        }

        var categoryIds = input.Items.Select(item => item.CategoryId).OfType<Guid>().Distinct().ToArray();
        if (categoryIds.Length > 0 && await _db.BudgetCategories.CountAsync(category => category.Kind == BudgetEvents.Purchase && categoryIds.Contains(category.Id), token) != categoryIds.Length)
        {
            return Invalid("Выберите существующие категории расходов.");
        }

        var result = await _classification.ApplyClassificationAsync(purchaseId, revision, input.Items.ToDictionary(item => item.ItemId, item => item.CategoryId), token, reclassify);
        if (result == PurchaseMutationResult.Applied)
        {
            _events.QueueSynchronization(ServerSynchronization.PurchaseClassification);
        }

        return PurchaseMutation(result);
    }
}
