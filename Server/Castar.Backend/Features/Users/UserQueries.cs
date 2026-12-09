using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Users;

public sealed class UserQueries
{
    private readonly CastarDbContext _db;

    public UserQueries(CastarDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<User>> ListAsync(
        bool hasTelegramId = false,
        CancellationToken cancellationToken = default)
    {
        var users = _db.Users.AsNoTracking();
        if (hasTelegramId)
        {
            users = users.Where(x => x.TelegramId != 0);
        }

        return await users.ToListAsync(cancellationToken);
    }

    public Task<User?> FindByTelegramIdAsync(
        long telegramId,
        CancellationToken cancellationToken = default) => _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.TelegramId == telegramId, cancellationToken);
    public Task<User?> FindAsync(
        Guid id,
        CancellationToken cancellationToken = default) => _db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id, cancellationToken);
}
