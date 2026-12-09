using Castar.Api;
using Castar.Backend.Features.Shared;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using static Castar.Backend.Features.Users.UserModel;

namespace Castar.Backend.Features.Users;

public sealed class CreateUserProfileHandler
{
    private readonly CastarDbContext _db;
    private readonly IBudgetEvents _events;
    private readonly UserQueries _users;

    public CreateUserProfileHandler(CastarDbContext db, IBudgetEvents events, UserQueries users)
    {
        _db = db;
        _events = events;
        _users = users;
    }

    public async Task<FeatureResult> HandleAsync(UserWriteDto input, CancellationToken cancellationToken)
    {
        if (Validate(input) is { } invalid)
        {
            return invalid;
        }

        if (await IsTelegramIdAssigned(input.TelegramId, _users, cancellationToken))
        {
            return DuplicateTelegramId();
        }

        var user = new User();
        Apply(user, input);
        _db.Entry(user).State = EntityState.Added;
        await _db.SaveChangesAsync(cancellationToken);
        _events.QueueSynchronization(ServerSynchronization.Users);
        return FeatureResults.Created($"/api/users/{user.Id}", ToDto(user));
    }
}
