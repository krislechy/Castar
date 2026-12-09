using Castar.Backend.Features.Budget;

namespace Castar.Server;

public static partial class CastarEndpoints
{
    private static async Task<IResult> GetBudgetOperations(DateTime start, DateTime finish,
        DateTimeOffset? startUtc, DateTimeOffset? finishUtc, BudgetOperationsQuery query, HttpResponse response,
        CancellationToken token, bool includeOpening = false)
    {
        if (!TryReadRange(start, finish, startUtc, finishUtc, out var first, out var last))
        {
            return InvalidInput("Укажите допустимый период.");
        }

        var operations = await query.ExecuteAsync(first, last, includeOpening, token);
        if (includeOpening)
        {
            response.Headers["X-Castar-Budget-Opening"] = "1";
        }

        return Results.Ok(operations);
    }
}
