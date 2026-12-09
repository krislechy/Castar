using Castar.Backend.Features.Budget;

namespace Castar.Server;

public static partial class CastarEndpoints
{
    private static async Task<IResult> GetBudgetCategoryBreakdown(DateTimeOffset startUtc,
        DateTimeOffset endExclusiveUtc, BudgetCategoryBreakdownQuery query, CancellationToken token)
    {
        var first = startUtc.UtcDateTime;
        var endExclusive = endExclusiveUtc.UtcDateTime;
        if (first >= endExclusive)
        {
            return InvalidInput("Укажите допустимый период.");
        }

        var breakdown = await query.ExecuteAsync(first, endExclusive, token);
        return Results.Ok(breakdown);
    }
}
