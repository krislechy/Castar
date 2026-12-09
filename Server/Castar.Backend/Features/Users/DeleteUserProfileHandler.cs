using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Persistence;

namespace Castar.Backend.Features.Users;

public sealed class DeleteUserProfileHandler
{
    private readonly CastarDbContext _db;
    private readonly IBudgetEvents _events;

    public DeleteUserProfileHandler(CastarDbContext db, IBudgetEvents events)
    {
        _db = db;
        _events = events;
    }

    public async Task<FeatureResult> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await _db.Users.FindAsync([id], cancellationToken);
        if (user is null)
        {
            return FeatureResults.NotFound();
        }

        _db.Users.Remove(user);
        await _db.SaveChangesAsync(cancellationToken);
        _events.QueueSynchronization(ServerSynchronization.Users);
        return FeatureResults.NoContent();
    }
}
