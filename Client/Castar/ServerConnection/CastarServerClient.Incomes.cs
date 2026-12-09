using Castar.Api;
using Castar.Models.DataBase;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient
{
    public Task<ObservableCollection<Income>> GetIncomesAsync(DateTime start, DateTime finish,
        CancellationToken cancellationToken = default) => GetIncomesAsync(start, finish, null, cancellationToken);

    internal async Task<ObservableCollection<Income>> GetIncomesAsync(DateTime start, DateTime finish,
        IReadOnlyDictionary<Guid, byte[]>? previousAvatars, CancellationToken cancellationToken)
    {
        var incomes = await GetIncomeRowsAsync(start, finish, cancellationToken);
        var users = incomes.Select(income => income.User).DistinctBy(user => user.Id).ToArray();
        if (users.Any(user => user.HasAvatar is null))
        {
            var legacyUsers = (await GetUsersAsync(cancellationToken)).ToDictionary(user => user.Id);
            return new ObservableCollection<Income>(incomes.Select(income =>
                ToIncome(income, legacyUsers.GetValueOrDefault(income.UserId))));
        }

        var usersById = users.ToDictionary(user => user.Id, ToUser);
        await Parallel.ForEachAsync(users.Where(user => user.HasAvatar == true),
            new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = 4 },
            async (user, token) =>
            {
                try
                {
                    usersById[user.Id].ImageRaw = await GetUserAvatarAsync(user.Id, token);
                }
                catch (Exception error) when (!token.IsCancellationRequested && IsConnectionError(error))
                {
                    if (error is not HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
                        && previousAvatars?.TryGetValue(user.Id, out var lastImage) == true)
                    {
                        usersById[user.Id].ImageRaw = lastImage;
                    }
                }
            });
        return new ObservableCollection<Income>(incomes.Select(income => ToIncome(income, usersById[income.UserId])));
    }

    internal Task<IncomeDto[]> GetIncomeRowsAsync(DateTime start, DateTime finish, CancellationToken cancellationToken) =>
        SendAsync<IncomeDto[]>(HttpMethod.Get, $"api/incomes?{DateQuery(start, finish)}", cancellationToken: cancellationToken);

    internal async Task<Income[]> GetIncomeAmountsAsync(DateTime start, DateTime finish, CancellationToken token) =>
        (await GetIncomeRowsAsync(start, finish, token).ConfigureAwait(false)).Select(row => ToIncome(row, null)).ToArray();

    public async Task<Income> AddIncomeAsync(Income income, CategorySelectionDto? category = null) =>
        ToIncome(await SendAsync<IncomeDto>(HttpMethod.Post, "api/incomes", IncomeWrite(income, category: category)), income.User);

    public async Task<Income> UpdateIncomeAsync(Income income, DateTime? unchangedInstant = null, CategorySelectionDto? category = null) =>
        ToIncome(await SendAsync<IncomeDto>(HttpMethod.Put, $"api/incomes/{income.Id:D}", IncomeWrite(income, unchangedInstant, category)), income.User);

    public Task<bool> DeleteIncomeAsync(Guid id) => DeleteAsync($"api/incomes/{id:D}");

    private IncomeWriteDto IncomeWrite(Income income, DateTime? unchangedInstant = null, CategorySelectionDto? category = null)
    {
        var instant = unchangedInstant ?? ReadSelectedTime(income.AddedOn);
        return new(income.User?.Id ?? income.UserId, income.Sum, income.Source, BudgetTime.InZone(instant, BudgetTime.Belgrade))
        {
            Currency = income.Currency,
            AddedOnUtc = BudgetTime.AsUtc(instant),
            Category = category
        };
    }

    private static Income ToIncome(IncomeDto dto, User? user) => new()
    {
        Id = dto.Id,
        UserId = dto.UserId,
        User = user ?? ToUser(dto.User),
        MessageId = dto.MessageId,
        Sum = dto.Sum,
        Currency = dto.Currency,
        Source = dto.Source,
        AddedOn = dto.AddedOnUtc?.UtcDateTime ?? ReadLegacyDate(dto.AddedOn),
        RateDate = dto.RateDate ?? DateOnly.FromDateTime(dto.AddedOn),
        CategoryId = dto.CategoryId,
        CategoryState = dto.CategoryConfirmed ? IncomeCategoryState.Confirmed : IncomeCategoryState.Pending
    };
}
