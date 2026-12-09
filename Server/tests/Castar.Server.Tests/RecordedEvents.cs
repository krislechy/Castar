using Castar.Backend.Features.Shared;

namespace Castar.Server.Tests;

internal sealed class RecordedEvents : IBudgetEvents
{
    public List<(BudgetChange Purchases, BudgetChange Incomes)> Changes { get; } = [];

    public Action? OnChange
    {
        get; set;
    }

    public void Queue(BudgetChange purchases, BudgetChange incomes)
    {
        if (!purchases.Changed && !incomes.Changed)
        {
            return;
        }

        OnChange?.Invoke();
        Changes.Add((purchases, incomes));
    }

    public void QueueSynchronization(string kind, long? revision = null)
    {
    }
}
