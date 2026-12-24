using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using SmartFactory.Application.Interfaces;
using SmartFactory.Infrastructure.Mqtt;
using SmartFactory.Simulator.Simulation;
using SmartFactory.Simulator.Workers;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = Host.CreateApplicationBuilder(args);

    builder.Services.AddSerilog((services, lc) => lc
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console());

    builder.Services.Configure<MqttOptions>(builder.Configuration.GetSection(MqttOptions.SectionName));
    builder.Services.Configure<SimulatorOptions>(builder.Configuration.GetSection(SimulatorOptions.SectionName));

    builder.Services.AddSingleton<FactorySimulatorEngine>();
    builder.Services.AddSingleton<IMqttCommunicationService, MqttCommunicationService>();
    builder.Services.AddHostedService<SimulatorWorker>();

    var host = builder.Build();
    await host.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "SmartFactory.Simulator terminated unexpectedly.");
}
finally
{
    await Log.CloseAndFlushAsync();
}
