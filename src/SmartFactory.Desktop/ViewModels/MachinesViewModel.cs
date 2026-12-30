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
using SmartFactory.Domain.Enums;

namespace SmartFactory.Desktop.ViewModels;

public partial class MachinesViewModel : ObservableObject
{
    private readonly FactoryApiClient _api;
    private readonly ObservableCollection<double> _tempHistory = [];
    private readonly ObservableCollection<double> _powerHistory = [];

    [ObservableProperty] private MachineSummaryDto? _selectedMachine;
    [ObservableProperty] private MachineDetailDto? _selectedDetail;
    [ObservableProperty] private string _statusFeedback = string.Empty;
    [ObservableProperty] private bool _isAdmin;

    // Editable operating parameters
    [ObservableProperty] private double _editTargetRpm;
    [ObservableProperty] private double _editTargetPressureBar;
    [ObservableProperty] private double _editIdealCycleTimeSeconds;

    // Editable warning & critical thresholds (Administrator)
    [ObservableProperty] private double _editWarnTemp;
    [ObservableProperty] private double _editCritTemp;
    [ObservableProperty] private double _editWarnPress;
    [ObservableProperty] private double _editCritPress;
    [ObservableProperty] private double _editWarnVib;
    [ObservableProperty] private double _editCritVib;
    [ObservableProperty] private double _editWarnPower;
    [ObservableProperty] private double _editCritPower;

    public ObservableCollection<MachineSummaryDto> Machines { get; } = [];
    public ISeries[] HistorySeries { get; }
    public Axis[] HistoryXAxes { get; }
    public Axis[] HistoryYAxes { get; }

    public MachinesViewModel(FactoryApiClient api)
    {
        _api = api;

        HistorySeries =
        [
            new LineSeries<double>
            {
                Name = "Temperature (°C)",
                Values = _tempHistory,
                Fill = null,
                GeometrySize = 4,
                Stroke = new SolidColorPaint(SKColor.Parse("#F59E0B"), 2.5f)
            },
            new LineSeries<double>
            {
                Name = "Power (kW)",
                Values = _powerHistory,
                Fill = null,
                GeometrySize = 4,
                Stroke = new SolidColorPaint(SKColor.Parse("#0EA5E9"), 2.5f)
            }
        ];

        HistoryXAxes =
        [
            new Axis { LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")) }
        ];

        HistoryYAxes =
        [
            new Axis
            {
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")),
                SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#293548"))
            }
        ];
    }

    partial void OnSelectedMachineChanged(MachineSummaryDto? value)
    {
        if (value is not null)
        {
            _ = LoadSelectedDetailsAsync(value.Id);
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var list = await _api.GetMachinesAsync();
        if (list is null) return;

        var previousId = SelectedMachine?.Id;
        Machines.Clear();
        foreach (var item in list)
        {
            Machines.Add(item);
        }

        SelectedMachine = previousId.HasValue
            ? Machines.FirstOrDefault(m => m.Id == previousId.Value) ?? Machines.FirstOrDefault()
            : Machines.FirstOrDefault();
    }

    public async Task LoadSelectedDetailsAsync(Guid machineId)
    {
        try
        {
            var detail = await _api.GetMachineDetailAsync(machineId);
            if (detail is not null)
            {
                ApplyDetail(detail);
            }

            var telemetry = await _api.GetMachineTelemetryAsync(machineId, 40);
            _tempHistory.Clear();
            _powerHistory.Clear();
            if (telemetry is not null)
            {
                foreach (var t in telemetry)
                {
                    _tempHistory.Add(t.TemperatureC);
                    _powerHistory.Add(t.PowerConsumptionKw);
                }
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Error loading machine details: {ex.Message}";
        }
    }

    public void ApplyLiveMachineUpdate(MachineSummaryDto updated)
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

    public void ApplyLiveTelemetry(MachineTelemetryDto telemetry)
    {
        if (SelectedDetail is null || SelectedDetail.Id != telemetry.MachineId) return;

        _tempHistory.Add(telemetry.TemperatureC);
        _powerHistory.Add(telemetry.PowerConsumptionKw);
        while (_tempHistory.Count > 40) _tempHistory.RemoveAt(0);
        while (_powerHistory.Count > 40) _powerHistory.RemoveAt(0);

        SelectedDetail = SelectedDetail with
        {
            TemperatureC = telemetry.TemperatureC,
            PressureBar = telemetry.PressureBar,
            MotorSpeedRpm = telemetry.MotorSpeedRpm,
            VibrationMmS = telemetry.VibrationMmS,
            PowerConsumptionKw = telemetry.PowerConsumptionKw,
            TotalProductionCount = telemetry.ProductionCount,
            TotalOperatingHours = Math.Round(telemetry.OperatingTimeHours, 2),
            Status = telemetry.Status,
            LastTelemetryAt = telemetry.Timestamp
        };
    }

    [RelayCommand] private Task StartMachineAsync() => SendCommandAsync(MachineCommandType.Start);
    [RelayCommand] private Task StopMachineAsync() => SendCommandAsync(MachineCommandType.Stop);
    [RelayCommand] private Task EmergencyStopAsync() => SendCommandAsync(MachineCommandType.EmergencyStop);
    [RelayCommand] private Task ReleaseEmergencyStopAsync() => SendCommandAsync(MachineCommandType.ReleaseEmergencyStop);
    [RelayCommand] private Task ResetFaultAsync() => SendCommandAsync(MachineCommandType.ResetFault);
    [RelayCommand] private Task EnterMaintenanceAsync() => SendCommandAsync(MachineCommandType.EnterMaintenance);
    [RelayCommand] private Task ExitMaintenanceAsync() => SendCommandAsync(MachineCommandType.ExitMaintenance);
    [RelayCommand] private Task ToggleSafetyDoorAsync() => SendCommandAsync(MachineCommandType.ToggleSafetyDoor);

    private async Task SendCommandAsync(MachineCommandType commandType)
    {
        if (SelectedMachine is null) return;
        try
        {
            var result = await _api.SendMachineCommandAsync(SelectedMachine.Id, new MachineCommandRequest(commandType));
            if (result is null) return;

            StatusFeedback = result.Succeeded
                ? result.Message
                : $"{result.Message} {string.Join(" | ", result.ViolatedInterlocks)}";

            await LoadSelectedDetailsAsync(SelectedMachine.Id);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Command failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveParametersAsync()
    {
        if (SelectedMachine is null) return;
        try
        {
            var updated = await _api.UpdateParametersAsync(
                SelectedMachine.Id,
                new UpdateMachineParametersRequest(EditTargetRpm, EditTargetPressureBar, EditIdealCycleTimeSeconds));
            if (updated is not null)
            {
                ApplyDetail(updated);
                StatusFeedback = $"Parameters applied to {updated.Code}.";
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Parameter update failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveThresholdsAsync()
    {
        if (SelectedMachine is null) return;
        try
        {
            var updated = await _api.UpdateThresholdsAsync(
                SelectedMachine.Id,
                new UpdateThresholdsRequest(
                    EditWarnTemp, EditCritTemp,
                    EditWarnPress, EditCritPress,
                    EditWarnVib, EditCritVib,
                    EditWarnPower, EditCritPower));
            if (updated is not null)
            {
                ApplyDetail(updated);
                StatusFeedback = $"Thresholds saved for {updated.Code}.";
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Threshold update failed (Admin required): {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ExportTelemetryCsvAsync()
    {
        if (SelectedMachine is null) return;
        try
        {
            var dialog = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"smartfactory-telemetry-{SelectedMachine.Code}-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                Title = $"Export {SelectedMachine.Code} Telemetry to CSV"
            };

            if (dialog.ShowDialog() != true) return;

            var csv = await _api.ExportMachineTelemetryCsvAsync(SelectedMachine.Id);
            await File.WriteAllTextAsync(dialog.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            StatusFeedback = $"Telemetry for {SelectedMachine.Code} exported to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Telemetry CSV export failed: {ex.Message}";
        }
    }

    private void ApplyDetail(MachineDetailDto detail)
    {
        SelectedDetail = detail;
        EditTargetRpm = detail.TargetRpm;
        EditTargetPressureBar = detail.TargetPressureBar;
        EditIdealCycleTimeSeconds = detail.IdealCycleTimeSeconds;
        EditWarnTemp = detail.WarningTemperatureC;
        EditCritTemp = detail.CriticalTemperatureC;
        EditWarnPress = detail.WarningPressureBar;
        EditCritPress = detail.CriticalPressureBar;
        EditWarnVib = detail.WarningVibrationMmS;
        EditCritVib = detail.CriticalVibrationMmS;
        EditWarnPower = detail.WarningPowerKw;
        EditCritPower = detail.CriticalPowerKw;
    }
}
