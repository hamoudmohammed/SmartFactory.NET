using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SmartFactory.Application.DTOs;
using SmartFactory.Desktop.Services;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Desktop.ViewModels;

public partial class ProductionViewModel(FactoryApiClient api) : ObservableObject
{
    [ObservableProperty] private ProductionOrderDto? _selectedOrder;
    [ObservableProperty] private string _statusFeedback = string.Empty;

    // Create order form
    [ObservableProperty] private string _newOrderNumber = $"PO-2026-{Random.Shared.Next(2000, 9999)}";
    [ObservableProperty] private string _newProductName = "Precision Valve Housing";
    [ObservableProperty] private string _newProductSku = "SKU-VLV-520";
    [ObservableProperty] private MachineSummaryDto? _newOrderMachine;
    [ObservableProperty] private int _newTargetQuantity = 400;
    [ObservableProperty] private double _newIdealCycleSeconds = 12.0;
    [ObservableProperty] private double _newPlannedMinutes = 180.0;

    // Batch recording inputs
    [ObservableProperty] private int _batchProduced = 25;
    [ObservableProperty] private int _batchRejected = 1;
    [ObservableProperty] private double _batchRuntimeMinutes = 6.0;
    [ObservableProperty] private double _batchEnergyKwh = 3.2;

    public ObservableCollection<ProductionOrderDto> Orders { get; } = [];
    public ObservableCollection<MachineSummaryDto> AvailableMachines { get; } = [];

    [RelayCommand]
    public async Task LoadAsync()
    {
        var orders = await api.GetProductionOrdersAsync();
        var machines = await api.GetMachinesAsync();

        Orders.Clear();
        if (orders is not null)
        {
            foreach (var o in orders) Orders.Add(o);
        }

        AvailableMachines.Clear();
        if (machines is not null)
        {
            foreach (var m in machines) AvailableMachines.Add(m);
            NewOrderMachine ??= AvailableMachines.FirstOrDefault();
        }

        SelectedOrder ??= Orders.FirstOrDefault();
    }

    [RelayCommand]
    private async Task CreateOrderAsync()
    {
        if (NewOrderMachine is null)
        {
            StatusFeedback = "Select a target machine first.";
            return;
        }

        try
        {
            var created = await api.CreateProductionOrderAsync(new CreateProductionOrderRequest(
                NewOrderNumber, NewProductName, NewProductSku, NewOrderMachine.Id,
                NewTargetQuantity, NewIdealCycleSeconds, NewPlannedMinutes));

            if (created is not null)
            {
                StatusFeedback = $"Order {created.OrderNumber} created for {created.MachineCode}.";
                NewOrderNumber = $"PO-2026-{Random.Shared.Next(2000, 9999)}";
                await LoadAsync();
                SelectedOrder = Orders.FirstOrDefault(o => o.Id == created.Id);
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Could not create order: {ex.Message}";
        }
    }

    [RelayCommand] private Task StartSelectedOrderAsync() => ChangeOrderStatusAsync(ProductionOrderStatus.InProgress);
    [RelayCommand] private Task PauseSelectedOrderAsync() => ChangeOrderStatusAsync(ProductionOrderStatus.Paused);
    [RelayCommand] private Task CompleteSelectedOrderAsync() => ChangeOrderStatusAsync(ProductionOrderStatus.Completed);

    private async Task ChangeOrderStatusAsync(ProductionOrderStatus status)
    {
        if (SelectedOrder is null) return;
        try
        {
            var updated = await api.UpdateOrderStatusAsync(SelectedOrder.Id, status);
            if (updated is not null)
            {
                StatusFeedback = $"Order {updated.OrderNumber} status changed to {updated.Status}.";
                await LoadAsync();
                SelectedOrder = Orders.FirstOrDefault(o => o.Id == updated.Id);
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Status update failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task RecordBatchAsync()
    {
        if (SelectedOrder is null) return;
        try
        {
            var updated = await api.RecordProductionBatchAsync(
                SelectedOrder.Id,
                new RecordProductionBatchRequest(BatchProduced, BatchRejected, BatchRuntimeMinutes, BatchEnergyKwh));
            if (updated is not null)
            {
                StatusFeedback = $"Recorded +{BatchProduced} units on {updated.OrderNumber} (OEE: {updated.OeePercent:F1}%).";
                await LoadAsync();
                SelectedOrder = Orders.FirstOrDefault(o => o.Id == updated.Id);
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Batch recording failed: {ex.Message}";
        }
    }
}

public partial class AlarmsViewModel(FactoryApiClient api) : ObservableObject
{
    [ObservableProperty] private AlarmDto? _selectedAlarm;
    [ObservableProperty] private string _selectedFilter = "All";
    [ObservableProperty] private MachineSummaryDto? _faultTargetMachine;
    [ObservableProperty] private string _selectedFaultCode = "OVERHEAT";
    [ObservableProperty] private string _statusFeedback = string.Empty;
    [ObservableProperty] private bool _isAdmin;

    public ObservableCollection<AlarmDto> Alarms { get; } = [];
    public ObservableCollection<MachineSummaryDto> Machines { get; } = [];
    public IReadOnlyList<string> FilterOptions { get; } = ["All", "Active", "Acknowledged", "Resolved"];
    public IReadOnlyList<string> FaultCodes { get; } = ["OVERHEAT", "OVERPRESSURE", "VIBRATION_SPIKE", "POWER_SURGE"];

    partial void OnSelectedFilterChanged(string value) => _ = LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        AlarmStatus? statusFilter = SelectedFilter switch
        {
            "Active" => AlarmStatus.Active,
            "Acknowledged" => AlarmStatus.Acknowledged,
            "Resolved" => AlarmStatus.Resolved,
            _ => null
        };

        var alarms = await api.GetAlarmsAsync(statusFilter);
        Alarms.Clear();
        if (alarms is not null)
        {
            foreach (var a in alarms) Alarms.Add(a);
        }

        if (Machines.Count == 0)
        {
            var machines = await api.GetMachinesAsync();
            if (machines is not null)
            {
                foreach (var m in machines) Machines.Add(m);
                FaultTargetMachine ??= Machines.FirstOrDefault();
            }
        }
    }

    public void UpsertLiveAlarm(AlarmDto alarm)
    {
        for (var i = 0; i < Alarms.Count; i++)
        {
            if (Alarms[i].Id == alarm.Id)
            {
                Alarms[i] = alarm;
                return;
            }
        }
        Alarms.Insert(0, alarm);
    }

    [RelayCommand]
    private async Task AcknowledgeSelectedAsync()
    {
        if (SelectedAlarm is null) return;
        try
        {
            var updated = await api.AcknowledgeAlarmAsync(SelectedAlarm.Id);
            if (updated is not null)
            {
                StatusFeedback = $"Alarm {updated.Code} acknowledged.";
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Acknowledge failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ResolveSelectedAsync()
    {
        if (SelectedAlarm is null) return;
        try
        {
            var updated = await api.ResolveAlarmAsync(SelectedAlarm.Id);
            if (updated is not null)
            {
                StatusFeedback = $"Alarm {updated.Code} resolved.";
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Resolve failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SimulateFaultAsync()
    {
        if (FaultTargetMachine is null) return;
        try
        {
            var alarm = await api.SimulateFaultAsync(
                FaultTargetMachine.Id,
                new SimulateFaultRequest(SelectedFaultCode, $"Simulated {SelectedFaultCode} fault triggered from desktop HMI."));
            if (alarm is not null)
            {
                StatusFeedback = $"Simulated fault {alarm.Code} triggered on {FaultTargetMachine.Code}.";
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Fault simulation failed (Admin required): {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        try
        {
            AlarmStatus? statusFilter = SelectedFilter switch
            {
                "Active" => AlarmStatus.Active,
                "Acknowledged" => AlarmStatus.Acknowledged,
                "Resolved" => AlarmStatus.Resolved,
                _ => null
            };

            var dialog = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"smartfactory-alarms-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                Title = "Export Alarms to CSV"
            };

            if (dialog.ShowDialog() != true) return;

            var csv = await api.ExportAlarmsCsvAsync(statusFilter);
            await File.WriteAllTextAsync(dialog.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            StatusFeedback = $"Alarms exported to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex)
        {
            StatusFeedback = $"CSV export failed: {ex.Message}";
        }
    }
}

public partial class MaintenanceViewModel(FactoryApiClient api) : ObservableObject
{
    [ObservableProperty] private MaintenanceRecordDto? _selectedRecord;
    [ObservableProperty] private MachineSummaryDto? _scheduleMachine;
    [ObservableProperty] private MaintenanceType _scheduleType = MaintenanceType.Preventive;
    [ObservableProperty] private string _scheduleTitle = "Scheduled Lubrication & Alignment Check";
    [ObservableProperty] private string _scheduleDescription = "Inspect bearings, cooling lines, and belt tension.";
    [ObservableProperty] private string _scheduleTechnician = "M. Weber";
    [ObservableProperty] private string _statusFeedback = string.Empty;

    public ObservableCollection<MaintenanceRecordDto> Records { get; } = [];
    public ObservableCollection<MachineSummaryDto> Machines { get; } = [];
    public ObservableCollection<RuleAnomalyAlertDto> RuleAnomalies { get; } = [];
    public IReadOnlyList<MaintenanceType> MaintenanceTypes { get; } = Enum.GetValues<MaintenanceType>();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var records = await api.GetMaintenanceRecordsAsync();
        var machines = await api.GetMachinesAsync();
        var anomalies = await api.GetRuleAnomaliesAsync();

        Records.Clear();
        if (records is not null)
        {
            foreach (var r in records) Records.Add(r);
        }

        Machines.Clear();
        if (machines is not null)
        {
            foreach (var m in machines) Machines.Add(m);
            ScheduleMachine ??= Machines.FirstOrDefault();
        }

        RuleAnomalies.Clear();
        if (anomalies is not null)
        {
            foreach (var a in anomalies) RuleAnomalies.Add(a);
        }
    }

    [RelayCommand]
    private async Task ScheduleMaintenanceAsync()
    {
        if (ScheduleMachine is null) return;
        try
        {
            var created = await api.ScheduleMaintenanceAsync(new CreateMaintenanceRecordRequest(
                ScheduleMachine.Id, ScheduleType, ScheduleTitle, ScheduleDescription, ScheduleTechnician, DateTimeOffset.UtcNow.AddDays(2)));
            if (created is not null)
            {
                StatusFeedback = $"Maintenance scheduled for {created.MachineCode}.";
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Failed to schedule maintenance: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task CompleteSelectedAsync()
    {
        if (SelectedRecord is null) return;
        try
        {
            var completed = await api.CompleteMaintenanceAsync(
                SelectedRecord.Id,
                new CompleteMaintenanceRequest(ScheduleTechnician, "Completed via SmartFactory.NET desktop console."));
            if (completed is not null)
            {
                StatusFeedback = $"Maintenance '{completed.Title}' marked completed.";
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            StatusFeedback = $"Failed to complete maintenance: {ex.Message}";
        }
    }
}
