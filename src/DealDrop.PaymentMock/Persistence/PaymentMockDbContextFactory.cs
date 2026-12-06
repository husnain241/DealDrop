using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DealDrop.PaymentMock.Persistence;

public sealed class PaymentMockDbContextFactory : IDesignTimeDbContextFactory<PaymentMockDbContext>
{
    public PaymentMockDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var options = new DbContextOptionsBuilder<PaymentMockDbContext>();
        PaymentMockPostgres.Configure(options, configuration, useMigrationRole: true);
        return new PaymentMockDbContext(options.Options);
    }
}
