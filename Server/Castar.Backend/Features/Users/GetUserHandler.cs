using Castar.Backend.Features.Shared;
using static Castar.Backend.Features.Users.UserModel;

namespace Castar.Backend.Features.Users;

public sealed class GetUserHandler
{
    private readonly UserQueries users;

    public GetUserHandler(UserQueries users)
    {
        this.users = users;
    }

    public async Task<FeatureResult> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await users.FindAsync(id, cancellationToken);
        return user is null ? FeatureResults.NotFound() : FeatureResults.Ok(ToDto(user));
    }
}
