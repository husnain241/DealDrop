using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DealDrop.Infrastructure.Persistence;

public sealed class DealDropDbContextFactory : IDesignTimeDbContextFactory<DealDropDbContext>
{
    public DealDropDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DealDropDbContext>();
        DealDropPersistence.Configure(
            options,
            key => Environment.GetEnvironmentVariable(key.Replace(":", "__", StringComparison.Ordinal)),
            useMigrationRole: true);
        return new DealDropDbContext(options.Options);
    }
}
