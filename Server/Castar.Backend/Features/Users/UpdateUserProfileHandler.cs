using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Persistence;
using static Castar.Backend.Features.Users.UserModel;

namespace Castar.Backend.Features.Users;

public sealed class UpdateUserProfileHandler
{
    private readonly CastarDbContext _db;
    private readonly IBudgetEvents _events;
    private readonly UserQueries _users;

    public UpdateUserProfileHandler(CastarDbContext db, IBudgetEvents events, UserQueries users)
    {
        _db = db;
        _events = events;
        _users = users;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid id,
        UserWriteDto input,
        CancellationToken cancellationToken)
    {
        if (Validate(input) is { } invalid)
        {
            return invalid;
        }

        var user = await _db.Users.FindAsync([id], cancellationToken);
        if (user is null)
        {
            return FeatureResults.NotFound();
        }

        if (user.TelegramId != input.TelegramId && await IsTelegramIdAssigned(input.TelegramId, _users, cancellationToken))
        {
            return DuplicateTelegramId();
        }

        Apply(user, input);
        await _db.SaveChangesAsync(cancellationToken);
        _events.QueueSynchronization(ServerSynchronization.Users);
        return FeatureResults.Ok(ToDto(user));
    }
}
