namespace Castar.Backend.Features.Shared;

public readonly record struct BudgetChange(bool Changed, int CreatedCount, Guid? EntityId, DateTime? AddedOn, DateTime? AffectedFrom = null)
{
    public BudgetChange AddCreation(Guid id, DateTime? addedOn) => Merge(new(true, 1, id, addedOn, addedOn));
    public BudgetChange AddChange(DateTime? affectedFrom) => Merge(new(true, 0, null, null, affectedFrom));
    public BudgetChange Merge(BudgetChange newer)
    {
        if (!Changed)
        {
            return newer;
        }

        if (!newer.Changed)
        {
            return this;
        }

        // One undated change invalidates the whole cache, even when batched with dated changes.
        DateTime? earliest = null;
        if (AffectedFrom is { } first && newer.AffectedFrom is { } second)
        {
            earliest = first < second ? first : second;
        }

        var latestCreation = newer.CreatedCount > 0 ? newer : this;
        return latestCreation with
        {
            AffectedFrom = earliest,
            CreatedCount = CreatedCount + newer.CreatedCount
        };
    }
}
