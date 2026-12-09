using Castar.Extensions;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Incomes.IncomeCategoryHistory;
using Castar.Api;
using Castar.Backend.Features.Users;
using Castar.Models.SettingsModel;
using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Incomes.IncomeModel;
using static Castar.Backend.Features.Categories.CategorySelectionRules;

namespace Castar.Backend.Features.Incomes;

public sealed class CreateIncomeHandler
{
    private readonly CastarDbContext _db;
    private readonly IncomeWriteCommitted? _publish;
    private readonly UserQueries users;
    private readonly SettingsModel settings;

    public CreateIncomeHandler(
        CastarDbContext db,
        UserQueries users,
        SettingsModel settings,
        IncomeWriteCommitted? publish = null)
    {
        _db = db;
        this.users = users;
        this.settings = settings;
        _publish = publish;
    }

    public async Task<FeatureResult> HandleAsync(IncomeWriteDto input, CancellationToken cancellationToken)
    {
        var policy = settings.ManualCurrencies;
        var currency = input.Currency is null ? policy.DefaultCurrency : ManualCurrencySettings.NormalizeCode(input.Currency);
        if (!policy.Allows(currency))
        {
            return InvalidManualCurrency(policy);
        }

        if (Validate(input, usesLegacyPrecision: false) is { } invalid)
        {
            return invalid;
        }

        if (!TryReadTime(input.AddedOn, input.AddedOnUtc, out var date))
        {
            return InvalidInput("Укажите допустимую дату начисления.");
        }

        var owner = await users.FindAsync(input.UserId, cancellationToken);
        if (owner is null)
        {
            return InvalidInput("Выберите существующего пользователя.");
        }

        if (!await IsValidCategoryAsync(input.Category, BudgetEvents.Income, _db, cancellationToken))
        {
            return InvalidInput("Выберите существующую категорию доходов.");
        }

        var income = new Income
        {
            CategoryId = input.Category?.Id,
            CategoryState = input.Category is null ? IncomeCategoryState.Pending : IncomeCategoryState.Confirmed
        };
        Apply(income, input with
        {
            Currency = currency
        }, owner, date);
        await AddAsync(income, cancellationToken, owner.TelegramId, owner);
        return FeatureResults.Created($"/api/incomes/{income.Id}", ToDto(income));
    }

    public async Task<Income> AddAsync(
        Income income,
        CancellationToken cancellationToken = default,
        long? telegramUserId = null,
        User? user = null)
    {
        if (telegramUserId is { } telegramId)
        {
            var owner = user is not null && user.Id != Guid.Empty ? user : await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.TelegramId == telegramId, cancellationToken) ?? throw new InvalidOperationException($"Пользователя с идентификатором {telegramId} нет в базе.");
            income.UserId = owner.Id;
            income.User = owner;
            income.AddedOn = income.AddedOn == default ? DateTime.UtcNow : income.AddedOn;
        }

        RoundLegacyAmount(income);
        if (income.CategoryState != IncomeCategoryState.Confirmed && income.CategoryId is null)
        {
            income.CategoryState = IncomeCategoryState.Pending;
            _db.Entry(income).State = EntityState.Added;
            await _db.SaveChangesAsync(cancellationToken);
            return income;
        }

        await using var transaction = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        await ConfirmCategoryAsync(_db, income, income.CategoryId, cancellationToken);
        _db.Entry(income).State = EntityState.Added;
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            _publish?.Invoke([income], income.AddedOn);
        }

        return income;
    }

    internal static void RoundLegacyAmount(Income income)
    {
        if (income.Currency is null)
        {
            income.Sum = income.Sum.RoundToCents();
        }
    }
}
