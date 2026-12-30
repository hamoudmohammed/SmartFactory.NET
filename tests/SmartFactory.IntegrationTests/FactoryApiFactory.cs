using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace SmartFactory.IntegrationTests;

public sealed class FactoryApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"smartfactory_it_{Guid.NewGuid():N}.db");

    public const string TestAdminPassword = "IntegrationAdmin#2026!";
    public const string TestOperatorPassword = "IntegrationOperator#2026!";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_dbPath}");
        builder.UseSetting("Jwt:Issuer", "SmartFactory.Api.Tests");
        builder.UseSetting("Jwt:Audience", "SmartFactory.Clients.Tests");
        builder.UseSetting("Jwt:SecretKey", "SuperSecretIntegrationTestSigningKey_2026_SmartFactory!");
        builder.UseSetting("Jwt:ExpirationMinutes", "60");
        builder.UseSetting("SeedUsers:AdminPassword", TestAdminPassword);
        builder.UseSetting("SeedUsers:OperatorPassword", TestOperatorPassword);
        builder.UseSetting("Mqtt:Enabled", "false");
        builder.UseSetting("Simulation:RunEmbeddedFallback", "false");
        builder.UseSetting("Swagger:Enabled", "true");
        builder.UseSetting("Cors:AllowedOrigins:0", "https://trusted.smartfactory.local");
        builder.UseSetting("RateLimiting:LoginPermitLimit", "50");
        builder.UseSetting("RateLimiting:LoginWindowSeconds", "60");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public new Task DisposeAsync()
    {
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch
        {
            // Ignore temp file cleanup lock
        }

        return Task.CompletedTask;
    }
}
