using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartFactory.Application.Interfaces;
using SmartFactory.Infrastructure.Mqtt;
using SmartFactory.Infrastructure.Persistence;
using SmartFactory.Infrastructure.Security;
using SmartFactory.Infrastructure.Services;

namespace SmartFactory.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Database:Provider"] ?? "PostgreSQL";
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? Environment.GetEnvironmentVariable("SMARTFACTORY_DB_CONNECTION");

        services.AddDbContext<SmartFactoryDbContext>(options =>
        {
            if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
            {
                options.UseSqlite(connectionString ?? "Data Source=smartfactory_local.db");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException(
                        "PostgreSQL connection string is not configured. Set ConnectionStrings:DefaultConnection or SMARTFACTORY_DB_CONNECTION.");
                }

                options.UseNpgsql(connectionString, npgsql =>
                    npgsql.MigrationsAssembly(typeof(SmartFactoryDbContext).Assembly.FullName));
            }
        });

        services.Configure<MqttOptions>(configuration.GetSection(MqttOptions.SectionName));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<SeedUsersOptions>(configuration.GetSection(SeedUsersOptions.SectionName));

        services.AddSingleton<JwtTokenGenerator>();
        services.AddSingleton<IMqttCommunicationService, MqttCommunicationService>();

        services.AddScoped<IMachineService, MachineService>();
        services.AddScoped<IProductionService, ProductionService>();
        services.AddScoped<IAlarmService, AlarmService>();
        services.AddScoped<IMaintenanceService, MaintenanceService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IAuthService, AuthService>();

        return services;
    }
}
