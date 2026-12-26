using System.Net.Http;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using SmartFactory.Desktop.Services;
using SmartFactory.Desktop.ViewModels;

namespace SmartFactory.Desktop;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File("logs/desktop-.log", rollingInterval: RollingInterval.Day)
            .CreateLogger();

        var services = new ServiceCollection();
        services.AddSingleton<HttpClient>();
        services.AddSingleton<FactoryApiClient>();
        services.AddSingleton<SignalRRealtimeClient>();
        services.AddSingleton<ThemeAndLocalizationService>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<MachinesViewModel>();
        services.AddSingleton<ProductionViewModel>();
        services.AddSingleton<AlarmsViewModel>();
        services.AddSingleton<MaintenanceViewModel>();
        services.AddSingleton<AnalyticsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        _serviceProvider = services.BuildServiceProvider();

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        mainWindow.DataContext = _serviceProvider.GetRequiredService<MainViewModel>();
        mainWindow.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_serviceProvider is not null)
        {
            var signalR = _serviceProvider.GetService<SignalRRealtimeClient>();
            if (signalR is not null)
            {
                await signalR.DisposeAsync();
            }

            await _serviceProvider.DisposeAsync();
        }

        await Log.CloseAndFlushAsync();
        base.OnExit(e);
    }
}
