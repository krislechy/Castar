using Castar.Backend.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Database;

public sealed class CreateDatabaseBackupHandler
{
    private readonly CastarDbContext database;

    public CreateDatabaseBackupHandler(CastarDbContext database)
    {
        this.database = database;
    }

    public async Task WriteAsync(string destinationPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var source = (SqliteConnection)database.Database.GetDbConnection();
        var destination = new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Pooling = false
        };
        await database.Database.OpenConnectionAsync(token);
        try
        {
            using var snapshot = new SqliteConnection(destination.ConnectionString);
            source.BackupDatabase(snapshot);
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }

        token.ThrowIfCancellationRequested();
    }
}
