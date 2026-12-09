using Castar.Models.DataBase;

namespace Castar.Backend.Features.Incomes;

public delegate void IncomeWriteCommitted(IReadOnlyList<Income> created, DateTime? affectedFrom);
