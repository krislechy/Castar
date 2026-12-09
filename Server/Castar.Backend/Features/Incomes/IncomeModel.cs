using Castar.Extensions;
using Castar.Backend.Features.Shared;
using Castar.Api;
using Castar.Backend.Features.Users;
using Castar.Models.DataBase;
using static Castar.Backend.Features.Shared.ApiInput;

namespace Castar.Backend.Features.Incomes;

public static class IncomeModel
{
    public static FeatureResult? Validate(IncomeWriteDto input, bool usesLegacyPrecision)
    {
        const decimal amountLimit = 10000000000000000000000m;
        var amount = usesLegacyPrecision ? input.Sum.RoundToCents() : input.Sum;
        if (amount <= -amountLimit || amount >= amountLimit || amount == 0)
        {
            return InvalidInput(usesLegacyPrecision ? "Укажите ненулевую сумму с точностью до копеек." : "Укажите допустимую ненулевую сумму.");
        }

        if (input.AddedOn < new DateTime(1753, 1, 1) || input.AddedOn > new DateTime(9999, 12, 31, 23, 59, 59, 997))
        {
            return InvalidInput("Укажите допустимую дату начисления.");
        }

        if (string.IsNullOrWhiteSpace(input.Source) || input.Source.Length > 400)
        {
            return InvalidInput("Укажите источник начисления длиной до 400 символов.");
        }

        return null;
    }

    public static void Apply(Income income, IncomeWriteDto input, User owner, DateTime date)
    {
        income.User = owner;
        income.Source = input.Source;
        income.Sum = input.Sum;
        income.Currency = input.Currency?.ToUpperInvariant() ?? income.Currency;
        income.AddedOn = date;
    }

    public static IncomeDto ToDto(Income income) => ToDto(income, UserModel.ToDto(income.User) with { ImageRaw = null });
    public static IncomeDto ToDto(
        Income income,
        UserDto owner) => new(income.Id, income.UserId, owner, income.MessageId, income.Sum, income.Source, BudgetTime.InZone(income.AddedOn, BudgetTime.Belgrade))
        {
            CategoryId = income.CategoryId,
            CategoryConfirmed = income.CategoryState == IncomeCategoryState.Confirmed,
            Currency = income.Currency,
            AddedOnUtc = BudgetTime.AsUtc(income.AddedOn),
            RateDate = income.RateDate
        };
}
