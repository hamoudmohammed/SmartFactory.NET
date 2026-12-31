using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.Win32;
using SkiaSharp;
using SmartFactory.Application.DTOs;
using SmartFactory.Desktop.Services;

namespace SmartFactory.Desktop.ViewModels;

public partial class AnalyticsViewModel : ObservableObject
{
    private readonly FactoryApiClient _api;
    private readonly ObservableCollection<double> _oeeValues = [];
    private readonly ObservableCollection<double> _powerValues = [];

    [ObservableProperty] private double _factoryOeePercent;
    [ObservableProperty] private double _factoryAvailabilityPercent;
    [ObservableProperty] private double _factoryPerformancePercent;
    [ObservableProperty] private double _factoryQualityPercent;
    [ObservableProperty] private double _totalEstimatedEnergyKwh;
    [ObservableProperty] private long _totalCompletedUnits;
    [ObservableProperty] private long _totalRejectedUnits;
    [ObservableProperty] private int _totalAlarmsLast24Hours;

    public ObservableCollection<MachineAnalyticsItemDto> MachineBreakdown { get; } = [];
    public ISeries[] MachineOeeSeries { get; }
    public Axis[] MachineOeeXAxes { get; }
    public Axis[] MachineOeeYAxes { get; }
    public ISeries[] MachinePowerSeries { get; }
    public Axis[] MachinePowerXAxes { get; }
    public Axis[] MachinePowerYAxes { get; }

    public AnalyticsViewModel(FactoryApiClient api)
    {
        _api = api;

        MachineOeeSeries =
        [
            new ColumnSeries<double>
            {
                Name = "OEE (%)",
                Values = _oeeValues,
                Fill = new SolidColorPaint(SKColor.Parse("#0EA5E9")),
                MaxBarWidth = 36
            }
        ];

        MachineOeeXAxes =
        [
            new Axis
            {
                Labels = [],
                TextSize = 11,
                MinStep = 1,
                ForceStepToMin = true,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8"))
            }
        ];

        MachineOeeYAxes =
        [
            new Axis
            {
                MinLimit = 0,
                MaxLimit = 100,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#293548"))
            }
        ];

        MachinePowerSeries =
        [
            new ColumnSeries<double>
            {
                Name = "Avg Power (kW)",
                Values = _powerValues,
                Fill = new SolidColorPaint(SKColor.Parse("#10B981")),
                MaxBarWidth = 36
            }
        ];

        MachinePowerXAxes =
        [
            new Axis
            {
                Labels = [],
                TextSize = 11,
                MinStep = 1,
                ForceStepToMin = true,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8"))
            }
        ];

        MachinePowerYAxes =
        [
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#293548"))
            }
        ];
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var summary = await _api.GetAnalyticsAsync();
        if (summary is null) return;

        FactoryOeePercent = summary.FactoryOeePercent;
        FactoryAvailabilityPercent = summary.FactoryAvailabilityPercent;
        FactoryPerformancePercent = summary.FactoryPerformancePercent;
        FactoryQualityPercent = summary.FactoryQualityPercent;
        TotalEstimatedEnergyKwh = summary.TotalEstimatedEnergyKwh;
        TotalCompletedUnits = summary.TotalCompletedUnits;
        TotalRejectedUnits = summary.TotalRejectedUnits;
        TotalAlarmsLast24Hours = summary.TotalAlarmsLast24Hours;

        MachineBreakdown.Clear();
        _oeeValues.Clear();
        _powerValues.Clear();

        var labels = new List<string>();
        foreach (var item in summary.MachineBreakdown)
        {
            MachineBreakdown.Add(item);
            labels.Add(item.MachineCode);
            _oeeValues.Add(item.OeePercent);
            _powerValues.Add(item.AveragePowerKw);
        }

        MachineOeeXAxes[0].Labels = labels;
        MachinePowerXAxes[0].Labels = labels;
    }
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly FactoryApiClient _api;
    private readonly ThemeAndLocalizationService _themeService;

    [ObservableProperty] private bool _isDarkTheme = true;
    [ObservableProperty] private string _selectedLanguage = "English";
    [ObservableProperty] private string _apiBaseUrl;
    [ObservableProperty] private UserDto? _currentUser;
    [ObservableProperty] private bool _isAdmin;
    [ObservableProperty] private string _statusFeedback = string.Empty;

    public ObservableCollection<AuditLogDto> AuditLogs { get; } = [];
    public IReadOnlyList<string> Languages { get; } = ["English", "Deutsch"];

    public SettingsViewModel(FactoryApiClient api, ThemeAndLocalizationService themeService)
    {
        _api = api;
        _themeService = themeService;
        _apiBaseUrl = api.BaseUrl;
    }

    partial void OnIsDarkThemeChanged(bool value) => _themeService.ApplyTheme(value);

    partial void OnSelectedLanguageChanged(string value)
    {
        _themeService.ApplyLanguage(value == "Deutsch" ? "de" : "en");
    }

    [RelayCommand]
    private void ApplyApiUrl()
    {
        _api.ConfigureBaseUrl(ApiBaseUrl);
        StatusFeedback = $"API endpoint set to {_api.BaseUrl}.";
    }

    [RelayCommand]
    public async Task LoadAuditLogsAsync()
    {
        if (!IsAdmin) return;
        try
        {
            var logs = await _api.GetAuditLogsAsync(80);
            AuditLogs.Clear();
            if (logs is not null)
            {
                foreach (var log in logs) AuditLogs.Add(log);
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Audit logs unavailable: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ExportAuditLogsCsvAsync()
    {
        if (!IsAdmin) return;
        try
        {
            var dialog = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"smartfactory-audit-logs-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                Title = "Export Security Audit Logs to CSV"
            };

            if (dialog.ShowDialog() != true) return;

            var csv = await _api.ExportAuditLogsCsvAsync();
            await File.WriteAllTextAsync(dialog.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            StatusFeedback = $"Audit logs exported to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Audit log CSV export failed: {ex.Message}";
        }
    }
}
