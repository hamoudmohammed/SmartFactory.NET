using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;
using SmartFactory.Api.Hubs;
using SmartFactory.Api.Middleware;
using SmartFactory.Api.Workers;
using SmartFactory.Application.Interfaces;
using SmartFactory.Infrastructure;
using SmartFactory.Infrastructure.Persistence;
using SmartFactory.Infrastructure.Security;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, lc) => lc
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console());

    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddSingleton<IRealtimeNotificationService, SignalRNotificationService>();
    builder.Services.AddHostedService<MqttBridgeWorker>();

    builder.Services.AddControllers()
        .AddJsonOptions(o =>
        {
            o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

    builder.Services.AddSignalR()
        .AddJsonProtocol(o =>
        {
            o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

    var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
    var jwtSecret = jwtSection["SecretKey"] ?? Environment.GetEnvironmentVariable("SMARTFACTORY_JWT_SECRET");
    if (string.IsNullOrWhiteSpace(jwtSecret) || jwtSecret.Length < 32)
    {
        throw new InvalidOperationException(
            "JWT signing key is missing or too short (< 32 chars). Configure Jwt:SecretKey or SMARTFACTORY_JWT_SECRET.");
    }

    builder.Services.PostConfigure<JwtOptions>(opt =>
    {
        if (string.IsNullOrWhiteSpace(opt.SecretKey))
        {
            opt.SecretKey = jwtSecret;
        }
    });

    var keyBytes = Encoding.UTF8.GetBytes(jwtSecret);

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = jwtSection["Issuer"] ?? "SmartFactory.Api",
                ValidAudience = jwtSection["Audience"] ?? "SmartFactory.Clients",
                IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
                ClockSkew = TimeSpan.FromMinutes(1)
            };

            // Support JWT authentication over SignalR WebSockets
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var accessToken = context.Request.Query["access_token"];
                    var path = context.HttpContext.Request.Path;
                    if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/factory"))
                    {
                        context.Token = accessToken;
                    }
                    return Task.CompletedTask;
                }
            };
        });

    builder.Services.AddAuthorization();

    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "SmartFactory.NET Industrial Monitoring API",
            Version = "v1",
            Description = "Simulated industrial monitoring, machine control, production OEE, alarm, and maintenance API. For simulation/portfolio use only."
        });

        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Enter your JWT Bearer token."
        });

        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = []
        });
    });

    builder.Services.AddCors(options =>
    {
        options.AddPolicy("DesktopAndDev", policy =>
            policy.AllowAnyHeader()
                  .AllowAnyMethod()
                  .SetIsOriginAllowed(_ => true)
                  .AllowCredentials());
    });

    var app = builder.Build();

    app.UseMiddleware<GlobalExceptionMiddleware>();
    app.UseSerilogRequestLogging();

    if (app.Environment.IsDevelopment() || app.Configuration.GetValue("Swagger:Enabled", true))
    {
        app.UseSwagger();
        app.UseSwaggerUI(c =>
        {
            c.SwaggerEndpoint("/swagger/v1/swagger.json", "SmartFactory.NET API v1");
            c.RoutePrefix = "swagger";
        });
    }

    app.UseCors("DesktopAndDev");
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();
    app.MapHub<FactoryHub>("/hubs/factory");
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription().AllowAnonymous();
    app.MapGet("/health", () => Results.Ok(new
    {
        status = "Healthy",
        service = "SmartFactory.Api",
        timestamp = DateTimeOffset.UtcNow
    })).AllowAnonymous();

    // Initialize database schema & demonstration seed data
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<SmartFactoryDbContext>();
        var seedOptions = scope.ServiceProvider.GetRequiredService<IOptions<SeedUsersOptions>>().Value;
        var seederLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseSeeder");

        if (db.Database.IsRelational() && db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
        {
            await db.Database.MigrateAsync();
        }
        else
        {
            await db.Database.EnsureCreatedAsync();
        }

        await DatabaseSeeder.SeedAsync(db, seedOptions, seederLogger);
    }

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "SmartFactory.Api terminated unexpectedly.");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

public partial class Program;
