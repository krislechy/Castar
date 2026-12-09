using static Castar.Backend.Features.Categories.CategorySelectionRules;
using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Castar.Backend.Features.Incomes;
using static Castar.Backend.Features.Shared.FeatureResults;

namespace Castar.Backend.Features.Classification;

public sealed class ApplyIncomeClassificationHandler
{
    private readonly CastarDbContext _db;
    private readonly IncomeClassification _classification;
    private readonly IBudgetEvents _events;

    public ApplyIncomeClassificationHandler(
        CastarDbContext db,
        IncomeClassification classification,
        IBudgetEvents events)
    {
        _db = db;
        _classification = classification;
        _events = events;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid id,
        long revision,
        CategorySelectionDto input,
        CancellationToken token)
    {
        if (revision < 0)
        {
            return Invalid("Укажите версию дохода.");
        }

        if (!await IsValidCategoryAsync(input, BudgetEvents.Income, _db, token))
        {
            return Invalid("Выберите существующую категорию доходов.");
        }

        switch (await _classification.ApplyClassificationAsync(id, revision, input.Id, token))
        {
            case IncomeClassificationResult.Applied:
                _events.QueueSynchronization(ServerSynchronization.IncomeClassification);
                return NoContent();
            case IncomeClassificationResult.NotFound:
                return NotFound();
            case IncomeClassificationResult.Conflict:
                return new FeatureResult(FeatureOutcome.Conflict, Title: "Доход уже изменился");
            default:
                return NoContent();
        }
    }
}
