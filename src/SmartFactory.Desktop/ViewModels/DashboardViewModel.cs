using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using SmartFactory.Application.DTOs;
using SmartFactory.Desktop.Services;

namespace SmartFactory.Desktop.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly FactoryApiClient _api;
    private readonly ObservableCollection<double> _avgTempPoints = [];
    private readonly ObservableCollection<double> _totalPowerPoints = [];
    private readonly ObservableCollection<double> _oeeBarValues = [0, 0, 0, 0];

    [ObservableProperty] private int _totalMachines;
    [ObservableProperty] private int _runningMachines;
    [ObservableProperty] private int _stoppedMachines;
    [ObservableProperty] private int _activeAlarms;
    [ObservableProperty] private int _criticalAlarms;
    [ObservableProperty] private long _totalProductionOutput;
    [ObservableProperty] private double _totalPowerConsumptionKw;
    [ObservableProperty] private double _averageOeePercent;
    [ObservableProperty] private double _availabilityPercent;
    [ObservableProperty] private double _performancePercent;
    [ObservableProperty] private double _qualityPercent;
    [ObservableProperty] private int _maintenanceDueCount;
    [ObservableProperty] private bool _mqttConnected;
    [ObservableProperty] private string _lastUpdatedDisplay = "--:--:--";

    public ObservableCollection<MachineSummaryDto> Machines { get; } = [];
    public ObservableCollection<MachineEventDto> RecentEvents { get; } = [];

    public ISeries[] TelemetryChartSeries { get; }
    public Axis[] TelemetryXAxes { get; }
    public Axis[] TelemetryYAxes { get; }
    public ISeries[] OeeChartSeries { get; }
    public Axis[] OeeChartXAxes { get; }
    public Axis[] OeeChartYAxes { get; }

    public DashboardViewModel(FactoryApiClient api)
    {
        _api = api;

        TelemetryChartSeries =
        [
            new LineSeries<double>
            {
                Name = "Avg Temp (°C)",
                Values = _avgTempPoints,
                Fill = null,
                GeometrySize = 5,
                Stroke = new SolidColorPaint(SKColor.Parse("#0EA5E9"), 2.5f),
                GeometryStroke = new SolidColorPaint(SKColor.Parse("#0EA5E9"), 2f)
            },
            new LineSeries<double>
            {
                Name = "Total Power (kW)",
                Values = _totalPowerPoints,
                Fill = null,
                GeometrySize = 5,
                Stroke = new SolidColorPaint(SKColor.Parse("#10B981"), 2.5f),
                GeometryStroke = new SolidColorPaint(SKColor.Parse("#10B981"), 2f)
            }
        ];

        TelemetryXAxes =
        [
            new Axis
            {
                Name = "Live Telemetry Window",
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                NamePaint = new SolidColorPaint(SKColor.Parse("#94A3B8"))
            }
        ];

        TelemetryYAxes =
        [
            new Axis
            {
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#293548"))
            }
        ];

        OeeChartSeries =
        [
            new ColumnSeries<double>
            {
                Name = "OEE %",
                Values = _oeeBarValues,
                Fill = new SolidColorPaint(SKColor.Parse("#0EA5E9")),
                MaxBarWidth = 40
            }
        ];

        OeeChartXAxes =
        [
            new Axis
            {
                Labels = ["Avail.", "Perf.", "Quality", "OEE"],
                TextSize = 12,
                MinStep = 1,
                ForceStepToMin = true,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8"))
            }
        ];

        OeeChartYAxes =
        [
            new Axis
            {
                MinLimit = 0,
                MaxLimit = 100,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#293548"))
            }
        ];
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var overview = await _api.GetDashboardOverviewAsync();
        if (overview is not null)
        {
            ApplyOverview(overview);
        }
    }

    public void ApplyOverview(DashboardOverviewDto overview)
    {
        TotalMachines = overview.TotalMachines;
        RunningMachines = overview.RunningMachines;
        StoppedMachines = overview.StoppedMachines;
        ActiveAlarms = overview.ActiveAlarms;
        CriticalAlarms = overview.CriticalAlarms;
        TotalProductionOutput = overview.TotalProductionOutput;
        TotalPowerConsumptionKw = overview.TotalPowerConsumptionKw;
        AverageOeePercent = overview.AverageOeePercent;
        AvailabilityPercent = overview.AverageAvailabilityPercent;
        PerformancePercent = overview.AveragePerformancePercent;
        QualityPercent = overview.AverageQualityPercent;
        MaintenanceDueCount = overview.MaintenanceDueCount;
        MqttConnected = overview.MqttConnected;
        LastUpdatedDisplay = overview.GeneratedAt.ToLocalTime().ToString("HH:mm:ss");

        Machines.Clear();
        foreach (var machine in overview.Machines)
        {
            Machines.Add(machine);
        }

        RecentEvents.Clear();
        foreach (var ev in overview.RecentEvents)
        {
            RecentEvents.Add(ev);
        }

        _oeeBarValues[0] = overview.AverageAvailabilityPercent;
        _oeeBarValues[1] = overview.AveragePerformancePercent;
        _oeeBarValues[2] = overview.AverageQualityPercent;
        _oeeBarValues[3] = overview.AverageOeePercent;

        if (overview.Machines.Count > 0)
        {
            var avgTemp = Math.Round(overview.Machines.Average(m => m.TemperatureC), 2);
            AppendTrendPoint(avgTemp, overview.TotalPowerConsumptionKw);
        }
    }

    public void ApplyMachineUpdate(MachineSummaryDto updated)
    {
        for (var i = 0; i < Machines.Count; i++)
        {
            if (Machines[i].Id == updated.Id)
            {
                Machines[i] = updated;
                break;
            }
        }
    }

    public void PrependEvent(MachineEventDto ev)
    {
        RecentEvents.Insert(0, ev);
        while (RecentEvents.Count > 25)
        {
            RecentEvents.RemoveAt(RecentEvents.Count - 1);
        }
    }

    private void AppendTrendPoint(double avgTemp, double totalPower)
    {
        _avgTempPoints.Add(avgTemp);
        _totalPowerPoints.Add(totalPower);

        while (_avgTempPoints.Count > 25) _avgTempPoints.RemoveAt(0);
        while (_totalPowerPoints.Count > 25) _totalPowerPoints.RemoveAt(0);
    }
}
