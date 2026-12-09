using Castar.Compontents;
using System.ComponentModel;

namespace Castar.Contents;

internal sealed record StatisticsTotal(string Label, string Amount, string Warning = "", bool IsLoading = false)
    : INotifyPropertyChanged
{
    public string Amount { get; set; } = Amount;
    public string Warning { get; set; } = Warning;
    public int Sign
    {
        get; init;
    }
    public bool HasReserveSelector
    {
        get; init;
    }
    public UncategorizedStatusState? CategoryStatus
    {
        get; init;
    }
    public bool HasCategoryStatus => CategoryStatus is not null;
    public string? AverageMonthlyExpenses
    {
        get; set;
    }
    public string? EstimatedDepletion
    {
        get; set;
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateReserve(StatisticsTotal source)
    {
        Amount = source.Amount;
        Warning = source.Warning;
        AverageMonthlyExpenses = source.AverageMonthlyExpenses;
        EstimatedDepletion = source.EstimatedDepletion;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
