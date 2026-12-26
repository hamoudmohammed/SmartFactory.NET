using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using SmartFactory.Desktop.Services;
using SmartFactory.Desktop.ViewModels;

namespace SmartFactory.Desktop;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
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
        var mainVm = _serviceProvider.GetRequiredService<MainViewModel>();
        mainWindow.DataContext = mainVm;
        mainWindow.Show();

        var captureArg = e.Args.FirstOrDefault(a => a.StartsWith("--capture-screenshots=", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(captureArg))
        {
            var outputDir = captureArg.Split('=', 2)[1].Trim('"');
            await RunAutomatedScreenshotCaptureAsync(mainWindow, mainVm, outputDir);
            Shutdown(0);
        }
    }

    private static async Task RunAutomatedScreenshotCaptureAsync(MainWindow window, MainViewModel vm, string outputDir)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            var apiUrl = Environment.GetEnvironmentVariable("SMARTFACTORY_CAPTURE_API_URL") ?? "http://localhost:5055";
            var username = Environment.GetEnvironmentVariable("SMARTFACTORY_CAPTURE_USER") ?? "admin";
            var password = Environment.GetEnvironmentVariable("SMARTFACTORY_CAPTURE_PASSWORD") ?? string.Empty;

            vm.ApiUrl = apiUrl;
            vm.LoginUsername = username;

            var signedIn = await vm.SignInAsync(password);
            if (!signedIn)
            {
                Log.Warning("Screenshot capture could not sign in: {Error}", vm.LoginError);
                return;
            }

            // Allow live telemetry and charts to populate
            await Task.Delay(3500);
            await CaptureVisualAsync(window, Path.Combine(outputDir, "dashboard-dark.png"));

            await vm.NavigateCommand.ExecuteAsync("Machines");
            await Task.Delay(1200);
            await CaptureVisualAsync(window, Path.Combine(outputDir, "machines-dark.png"));

            await vm.NavigateCommand.ExecuteAsync("Production");
            await Task.Delay(900);
            await CaptureVisualAsync(window, Path.Combine(outputDir, "production-dark.png"));

            await vm.NavigateCommand.ExecuteAsync("Analytics");
            await Task.Delay(1200);
            await CaptureVisualAsync(window, Path.Combine(outputDir, "analytics-dark.png"));

            // Demonstrate Light theme + German localization
            vm.Settings.IsDarkTheme = false;
            vm.Settings.SelectedLanguage = "Deutsch";
            await vm.NavigateCommand.ExecuteAsync("Dashboard");
            await Task.Delay(1200);
            await CaptureVisualAsync(window, Path.Combine(outputDir, "dashboard-light-de.png"));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Screenshot capture encountered an error.");
        }
    }

    private static async Task CaptureVisualAsync(Window window, string filePath)
    {
        window.UpdateLayout();
        await Task.Delay(350);

        var width = (int)Math.Max(1280, window.ActualWidth);
        var height = (int)Math.Max(800, window.ActualHeight);

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        await using var fs = File.Create(filePath);
        encoder.Save(fs);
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
