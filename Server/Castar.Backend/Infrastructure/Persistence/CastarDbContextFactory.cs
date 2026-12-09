using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Castar.Backend.Persistence;

public sealed class CastarDbContextFactory : IDesignTimeDbContextFactory<CastarDbContext>
{
    public CastarDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<CastarDbContext>().UseSqlite("Data Source=castar.design.sqlite;Foreign Keys=True").Options);
}
