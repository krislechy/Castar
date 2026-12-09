namespace Castar.Backend.Features.Shared;

public interface IBudgetEvents
{
    void Queue(BudgetChange purchases, BudgetChange incomes);
    void QueueSynchronization(string kind, long? revision = null);
}
