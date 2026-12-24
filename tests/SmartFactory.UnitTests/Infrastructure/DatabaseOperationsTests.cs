using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartFactory.Infrastructure.Persistence;
using SmartFactory.Infrastructure.Security;
using Xunit;

namespace SmartFactory.UnitTests.Infrastructure;

public class DatabaseOperationsTests
{
    [Fact]
    public async Task DatabaseSeeder_CreatesExpectedMachinesOrdersMaintenanceAndUsers()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<SmartFactoryDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new SmartFactoryDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var seedUsers = new SeedUsersOptions
        {
            AdminPassword = "TestAdmin#2026!",
            OperatorPassword = "TestOperator#2026!"
        };

        await DatabaseSeeder.SeedAsync(db, seedUsers);

        Assert.Equal(6, await db.Machines.CountAsync());
        Assert.Equal(5, await db.ProductionOrders.CountAsync());
        Assert.Equal(3, await db.MaintenanceRecords.CountAsync());
        Assert.Equal(2, await db.Users.CountAsync());
        Assert.True(await db.MachineTelemetry.CountAsync() >= 120);
        Assert.Equal(1, await db.Alarms.CountAsync());

        var admin = await db.Users.SingleAsync(u => u.Username == "admin");
        Assert.True(PasswordHasher.Verify("TestAdmin#2026!", admin.PasswordHash));
        Assert.False(PasswordHasher.Verify("WrongPassword", admin.PasswordHash));
    }

    [Fact]
    public async Task DatabaseSeeder_IsIdempotentOnRepeatedCalls()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<SmartFactoryDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new SmartFactoryDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var seedUsers = new SeedUsersOptions
        {
            AdminPassword = "TestAdmin#2026!",
            OperatorPassword = "TestOperator#2026!"
        };

        await DatabaseSeeder.SeedAsync(db, seedUsers);
        await DatabaseSeeder.SeedAsync(db, seedUsers);

        Assert.Equal(6, await db.Machines.CountAsync());
        Assert.Equal(2, await db.Users.CountAsync());
    }
}
