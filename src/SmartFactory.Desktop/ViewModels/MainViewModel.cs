using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartFactory.Application.DTOs;
using SmartFactory.Desktop.Services;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Desktop.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly FactoryApiClient _api;
    private readonly SignalRRealtimeClient _signalR;
    private readonly ThemeAndLocalizationService _themeService;

    [ObservableProperty] private bool _isAuthenticated;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _apiUrl = "http://localhost:5000";
    [ObservableProperty] private string _loginUsername = "admin";
    [ObservableProperty] private string _loginError = string.Empty;

    [ObservableProperty] private UserDto? _currentUser;
    [ObservableProperty] private bool _isRealtimeConnected;
    [ObservableProperty] private int _activeAlarmBadgeCount;
    [ObservableProperty] private ObservableObject _currentViewModel;
    [ObservableProperty] private string _activeSection = "Dashboard";

    public DashboardViewModel Dashboard { get; }
    public MachinesViewModel Machines { get; }
    public ProductionViewModel Production { get; }
    public AlarmsViewModel Alarms { get; }
    public MaintenanceViewModel Maintenance { get; }
    public AnalyticsViewModel Analytics { get; }
    public SettingsViewModel Settings { get; }

    public MainViewModel(
        FactoryApiClient api,
        SignalRRealtimeClient signalR,
        ThemeAndLocalizationService themeService,
        DashboardViewModel dashboard,
        MachinesViewModel machines,
        ProductionViewModel production,
        AlarmsViewModel alarms,
        MaintenanceViewModel maintenance,
        AnalyticsViewModel analytics,
        SettingsViewModel settings)
    {
        _api = api;
        _signalR = signalR;
        _themeService = themeService;

        Dashboard = dashboard;
        Machines = machines;
        Production = production;
        Alarms = alarms;
        Maintenance = maintenance;
        Analytics = analytics;
        Settings = settings;
        _currentViewModel = dashboard;

        WireRealtimeEvents();
    }

    private void WireRealtimeEvents()
    {
        _signalR.ConnectionStateChanged += connected => RunOnUi(() => IsRealtimeConnected = connected);

        _signalR.DashboardUpdated += overview => RunOnUi(() =>
        {
            Dashboard.ApplyOverview(overview);
            ActiveAlarmBadgeCount = overview.ActiveAlarms;
        });

        _signalR.MachineUpdated += machine => RunOnUi(() =>
        {
            Dashboard.ApplyMachineUpdate(machine);
            Machines.ApplyLiveMachineUpdate(machine);
        });

        _signalR.TelemetryReceived += telemetry => RunOnUi(() =>
        {
            Machines.ApplyLiveTelemetry(telemetry);
        });

        _signalR.AlarmTriggered += alarm => RunOnUi(() =>
        {
            Alarms.UpsertLiveAlarm(alarm);
        });

        _signalR.MachineEventLogged += ev => RunOnUi(() =>
        {
            Dashboard.PrependEvent(ev);
        });
    }

    public async Task<bool> SignInAsync(string password)
    {
        LoginError = string.Empty;
        IsBusy = true;

        try
        {
            _api.ConfigureBaseUrl(ApiUrl);
            var response = await _api.LoginAsync(LoginUsername, password);
            if (response is null)
            {
                LoginError = "Invalid credentials or backend unreachable.";
                return false;
            }

            CurrentUser = response.User;
            var isAdmin = response.User.Role == UserRole.Administrator;
            Machines.IsAdmin = isAdmin;
            Alarms.IsAdmin = isAdmin;
            Settings.IsAdmin = isAdmin;
            Settings.CurrentUser = response.User;
            Settings.ApiBaseUrl = _api.BaseUrl;

            IsAuthenticated = true;

            await Dashboard.LoadAsync();
            ActiveAlarmBadgeCount = Dashboard.ActiveAlarms;
            await Machines.LoadAsync();
            await Production.LoadAsync();
            await Alarms.LoadAsync();
            await Maintenance.LoadAsync();
            await Analytics.LoadAsync();
            if (isAdmin)
            {
                await Settings.LoadAuditLogsAsync();
            }

            try
            {
                await _signalR.ConnectAsync(_api.BaseUrl, response.AccessToken);
            }
            catch
            {
                IsRealtimeConnected = false;
            }

            return true;
        }
        catch (Exception ex)
        {
            LoginError = $"Connection failed: {ex.Message}";
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        await _signalR.DisconnectAsync();
        _api.SetBearerToken(null);
        CurrentUser = null;
        IsAuthenticated = false;
        ActiveSection = "Dashboard";
        CurrentViewModel = Dashboard;
    }

    [RelayCommand]
    private async Task NavigateAsync(string section)
    {
        ActiveSection = section;
        switch (section)
        {
            case "Dashboard":
                CurrentViewModel = Dashboard;
                await Dashboard.LoadAsync();
                break;
            case "Machines":
                CurrentViewModel = Machines;
                await Machines.LoadAsync();
                break;
            case "Production":
                CurrentViewModel = Production;
                await Production.LoadAsync();
                break;
            case "Alarms":
                CurrentViewModel = Alarms;
                await Alarms.LoadAsync();
                break;
            case "Maintenance":
                CurrentViewModel = Maintenance;
                await Maintenance.LoadAsync();
                break;
            case "Analytics":
                CurrentViewModel = Analytics;
                await Analytics.LoadAsync();
                break;
            case "Settings":
                CurrentViewModel = Settings;
                await Settings.LoadAuditLogsAsync();
                break;
        }
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        Settings.IsDarkTheme = !Settings.IsDarkTheme;
    }

    [RelayCommand]
    private void ToggleLanguage()
    {
        Settings.SelectedLanguage = Settings.SelectedLanguage == "English" ? "Deutsch" : "English";
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }
}
