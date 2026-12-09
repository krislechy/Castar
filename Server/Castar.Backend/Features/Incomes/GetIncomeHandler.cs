using Castar.Backend.Features.Users;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Incomes.IncomeModel;

namespace Castar.Backend.Features.Incomes;

public sealed class GetIncomeHandler
{
    private readonly IncomeQueries incomes;
    private readonly UserQueries users;

    public GetIncomeHandler(IncomeQueries incomes, UserQueries users)
    {
        this.incomes = incomes;
        this.users = users;
    }

    public async Task<FeatureResult> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var income = await incomes.FindAsync(id, cancellationToken);
        if (income is null)
        {
            return FeatureResults.NotFound();
        }

        var owner = await users.FindAsync(income.UserId, cancellationToken);
        if (owner is null)
        {
            return FeatureResults.NotFound();
        }

        income.User = owner;
        return FeatureResults.Ok(ToDto(income));
    }
}
