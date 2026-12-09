using Castar.Backend.Persistence;

namespace Castar.Backend.Features.Database;

public sealed class CheckDatabaseHandler
{
    private readonly CastarDbContext database;

    public CheckDatabaseHandler(CastarDbContext database)
    {
        this.database = database;
    }

    public Task<bool> HandleAsync(CancellationToken token)
    {
        return database.Database.CanConnectAsync(token);
    }
}
