using Castar.Backend.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Users;

public sealed class GetUserAvatarHandler
{
    private readonly CastarDbContext database;

    public GetUserAvatarHandler(CastarDbContext database)
    {
        this.database = database;
    }

    public Task<byte[]?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        return database.Users.AsNoTracking()
            .Where(user => user.Id == id)
            .Select(user => user.ImageRaw)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
