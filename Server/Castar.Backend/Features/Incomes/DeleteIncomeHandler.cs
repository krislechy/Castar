using Castar.Backend.Persistence;

namespace Castar.Backend.Features.Incomes;

public sealed class DeleteIncomeHandler
{
    private readonly CastarDbContext _db;
    private readonly IncomeWriteCommitted? _publish;

    public DeleteIncomeHandler(CastarDbContext db, IncomeWriteCommitted? publish = null)
    {
        _db = db;
        _publish = publish;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var transaction = _db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        var income = await _db.Incomes.FindAsync([id], cancellationToken);
        if (income is null)
        {
            return false;
        }

        _db.Incomes.Remove(income);
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            _publish?.Invoke([], income.AddedOn);
        }

        return true;
    }
}
