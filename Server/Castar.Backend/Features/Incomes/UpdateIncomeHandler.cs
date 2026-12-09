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

public sealed class UpdateIncomeHandler
{
    private readonly CastarDbContext _db;
    private readonly IncomeWriteCommitted? _publish;
    private readonly IncomeQueries repository;
    private readonly UserQueries users;
    private readonly SettingsModel settings;

    public UpdateIncomeHandler(
        CastarDbContext db,
        IncomeQueries repository,
        UserQueries users,
        SettingsModel settings,
        IncomeWriteCommitted? publish = null)
    {
        _db = db;
        this.repository = repository;
        this.users = users;
        this.settings = settings;
        _publish = publish;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid id,
        IncomeWriteDto input,
        CancellationToken cancellationToken)
    {
        var income = await repository.FindAsync(id, cancellationToken);
        if (income is null)
        {
            return FeatureResults.NotFound();
        }

        if (input.Currency is not null)
        {
            var policy = settings.ManualCurrencies;
            if (ManualCurrencySettings.NormalizeCode(input.Currency) is not { } currency || (!string.Equals(currency, income.Currency, StringComparison.OrdinalIgnoreCase) && !policy.Allows(currency)))
            {
                return InvalidManualCurrency(policy);
            }

            input = input with
            {
                Currency = currency
            };
        }

        if (Validate(input, usesLegacyPrecision: (input.Currency ?? income.Currency) is null) is { } invalid)
        {
            return invalid;
        }

        if (!TryReadTime(input.AddedOn, input.AddedOnUtc, out var date, income.AddedOn))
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

        Apply(income, input, owner, date);
        if (input.Category is not null)
        {
            income.CategoryId = input.Category.Id;
        }

        await UpdateAsync(income, updateCategory: input.Category is not null, cancellationToken);
        return FeatureResults.Ok(ToDto(income));
    }

    public async Task UpdateAsync(
        Income income,
        bool updateCategory = false,
        CancellationToken cancellationToken = default)
    {
        if (income.User is { } owner && owner.Id != income.UserId)
        {
            income.UserId = owner.Id;
            income.MessageId = 0;
        }

        CreateIncomeHandler.RoundLegacyAmount(income);
        await using var transaction = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        var current = await _db.Incomes.FindAsync([income.Id], cancellationToken) ?? throw new DbUpdateConcurrencyException("Запись больше не существует.");
        var oldDate = current.AddedOn;
        current.UserId = income.UserId;
        current.MessageId = income.MessageId;
        var classificationChanged = UpdateSource(current, income.Source) || current.AddedOn != income.AddedOn || updateCategory;
        current.Sum = income.Sum;
        current.Currency = income.Currency ?? current.Currency;
        current.AddedOn = income.AddedOn;
        if (updateCategory)
        {
            await ConfirmCategoryAsync(_db, current, income.CategoryId, cancellationToken);
        }

        if (classificationChanged)
        {
            current.CategoryRevision = checked(current.CategoryRevision + 1);
        }

        var changes = await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            if (changes > 0)
            {
                _publish?.Invoke([], oldDate < current.AddedOn ? oldDate : current.AddedOn);
            }
        }

        income.Currency = current.Currency;
        income.RateDate = current.RateDate;
        income.CategoryId = current.CategoryId;
        income.CategoryState = current.CategoryState;
        income.CategoryRevision = current.CategoryRevision;
    }
}
