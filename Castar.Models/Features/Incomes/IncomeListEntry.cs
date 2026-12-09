using Castar.Models.DataBase;

namespace Castar.Backend.Features.Incomes;

public sealed record IncomeListEntry(Income Income, IncomeOwner Owner);
