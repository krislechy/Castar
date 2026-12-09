using Castar.Api;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Incomes.IncomeModel;

namespace Castar.Backend.Features.Incomes;

public sealed class ListIncomesHandler
{
    private readonly IncomeQueries incomes;

    public ListIncomesHandler(IncomeQueries incomes)
    {
        this.incomes = incomes;
    }

    public async Task<FeatureResult> HandleAsync(
        DateTime start,
        DateTime finish,
        DateTimeOffset? startUtc,
        DateTimeOffset? finishUtc,
        CancellationToken token)
    {
        if (!TryReadRange(start, finish, startUtc, finishUtc, out var first, out var last))
        {
            return InvalidInput("Укажите допустимый период.");
        }

        var entries = await incomes.ListAsync(first, last, token);
        return FeatureResults.Ok(entries.Select(entry => ToDto(entry.Income, new UserDto(entry.Owner.Id, entry.Owner.TelegramId, entry.Owner.Name, entry.Owner.Sex, entry.Owner.Color, null) { TelegramNotificationsEnabled = entry.Owner.TelegramNotificationsEnabled, HasAvatar = entry.Owner.HasAvatar }))
            .ToArray());
    }
}
