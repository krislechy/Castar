using Castar.Api;
using static Castar.Backend.Features.Users.UserModel;

namespace Castar.Backend.Features.Users;

public sealed class ListUsersHandler
{
    private readonly UserQueries users;

    public ListUsersHandler(UserQueries users)
    {
        this.users = users;
    }

    public async Task<UserDto[]> HandleAsync(CancellationToken token) => (await users.ListAsync(cancellationToken: token)).Select(ToDto).ToArray();
}
