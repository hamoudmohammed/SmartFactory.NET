using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SmartFactory.Infrastructure.Persistence;

public sealed class SmartFactoryDbContextFactory : IDesignTimeDbContextFactory<SmartFactoryDbContext>
{
    public SmartFactoryDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("SMARTFACTORY_DB_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=smartfactory;Username=postgres;Password=postgres";

        var optionsBuilder = new DbContextOptionsBuilder<SmartFactoryDbContext>();
        optionsBuilder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsAssembly(typeof(SmartFactoryDbContext).Assembly.FullName));

        return new SmartFactoryDbContext(optionsBuilder.Options);
    }
}
