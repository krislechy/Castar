using Castar.Extensions;
using System.Collections.Generic;

namespace Castar.Contents;

internal sealed class IncomesViewModel : PeriodComparison
{
    private bool isLoading;
    private bool hasLoaded;
    private string summaryCurrency = "";
    private string status = "";
    private IReadOnlyList<IncomeDisplayRow> incomes = [];

    public bool IsLoading
    {
        get => isLoading;
        set => SetField(ref isLoading, value);
    }
    public string Status
    {
        get => status;
        set => SetField(ref status, value);
    }
    public bool HasLoaded
    {
        get => hasLoaded;
        set
        {
            if (SetField(ref hasLoaded, value))
            {
                OnPropertyChanged(nameof(TotalSum));
            }
        }
    }
    public string TotalSum
    {
        get
        {
            if (!hasLoaded)
            {
                return "—";
            }

            if (Incomes.Count == 0)
            {
                return 0m.ToMoneyText(summaryCurrency);
            }

            var total = IncomeDisplayRow.FormatTotals(Incomes);
            return total is { Length: > 0 } ? total : "—";
        }
    }

    public string SummaryCurrency
    {
        get => summaryCurrency;
        set
        {
            if (SetField(ref summaryCurrency, value))
            {
                OnPropertyChanged(nameof(TotalSum));
            }
        }
    }
    public IReadOnlyList<IncomeDisplayRow> Incomes
    {
        get => incomes;
        set
        {
            if (SetField(ref incomes, value))
            {
                OnPropertyChanged(nameof(TotalSum));
            }
        }
    }
}
