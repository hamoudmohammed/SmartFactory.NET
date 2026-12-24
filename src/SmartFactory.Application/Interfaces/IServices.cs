using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Application.DTOs;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Application.Interfaces;

public interface IMachineService
{
    Task<IReadOnlyList<MachineSummaryDto>> GetAllAsync(CancellationToken ct = default);
    Task<MachineDetailDto?> GetByIdAsync(Guid machineId, CancellationToken ct = default);
    Task<MachineDetailDto?> GetByCodeAsync(string machineCode, CancellationToken ct = default);
    Task<IReadOnlyList<MachineTelemetryDto>> GetTelemetryHistoryAsync(Guid machineId, int limit = 100, CancellationToken ct = default);
    Task<IReadOnlyList<MachineEventDto>> GetRecentEventsAsync(Guid? machineId = null, int limit = 50, CancellationToken ct = default);
    Task<CommandExecutionResultDto> ExecuteCommandAsync(Guid machineId, MachineCommandRequest request, string username, Guid? userId, CancellationToken ct = default);
    Task<MachineDetailDto?> UpdateParametersAsync(Guid machineId, UpdateMachineParametersRequest request, string username, Guid? userId, CancellationToken ct = default);
    Task<MachineDetailDto?> UpdateThresholdsAsync(Guid machineId, UpdateThresholdsRequest request, string username, Guid? userId, CancellationToken ct = default);
    Task IngestTelemetryAsync(TelemetryMqttMessage message, CancellationToken ct = default);
    Task IngestStatusUpdateAsync(StatusMqttMessage message, CancellationToken ct = default);
}

public interface IProductionService
{
    Task<IReadOnlyList<ProductionOrderDto>> GetOrdersAsync(ProductionOrderStatus? status = null, CancellationToken ct = default);
    Task<ProductionOrderDto?> GetOrderByIdAsync(Guid orderId, CancellationToken ct = default);
    Task<ProductionOrderDto> CreateOrderAsync(CreateProductionOrderRequest request, string username, Guid? userId, CancellationToken ct = default);
    Task<ProductionOrderDto?> UpdateOrderStatusAsync(Guid orderId, ProductionOrderStatus newStatus, string username, Guid? userId, CancellationToken ct = default);
    Task<ProductionOrderDto?> RecordProductionBatchAsync(Guid orderId, RecordProductionBatchRequest request, string username, Guid? userId, CancellationToken ct = default);
}

public interface IAlarmService
{
    Task<IReadOnlyList<AlarmDto>> GetAlarmsAsync(AlarmStatus? status = null, Guid? machineId = null, int limit = 100, CancellationToken ct = default);
    Task<AlarmDto?> AcknowledgeAsync(Guid alarmId, string username, Guid? userId, CancellationToken ct = default);
    Task<AlarmDto?> ResolveAsync(Guid alarmId, string username, Guid? userId, CancellationToken ct = default);
    Task<AlarmDto> SimulateFaultAsync(Guid machineId, SimulateFaultRequest request, string username, Guid? userId, CancellationToken ct = default);
}

public interface IMaintenanceService
{
    Task<IReadOnlyList<MaintenanceRecordDto>> GetRecordsAsync(Guid? machineId = null, MaintenanceStatus? status = null, CancellationToken ct = default);
    Task<MaintenanceRecordDto> ScheduleAsync(CreateMaintenanceRecordRequest request, string username, Guid? userId, CancellationToken ct = default);
    Task<MaintenanceRecordDto?> CompleteAsync(Guid recordId, CompleteMaintenanceRequest request, string username, Guid? userId, CancellationToken ct = default);
    Task<IReadOnlyList<RuleAnomalyAlertDto>> GetRuleAnomaliesAsync(CancellationToken ct = default);
}

public interface IDashboardService
{
    Task<DashboardOverviewDto> GetOverviewAsync(CancellationToken ct = default);
    Task<AnalyticsSummaryDto> GetAnalyticsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogDto>> GetAuditLogsAsync(int limit = 100, CancellationToken ct = default);
}

public interface IAuthService
{
    Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<UserDto>> GetUsersAsync(CancellationToken ct = default);
    Task<UserDto> RegisterUserAsync(RegisterUserRequest request, string createdBy, Guid? createdByUserId, CancellationToken ct = default);
}

public interface IMqttCommunicationService
{
    bool IsConnected { get; }
    event Func<string, string, CancellationToken, Task>? MessageReceived;
    Task StartAsync(CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
    Task SubscribeAsync(string topicFilter, CancellationToken ct = default);
    Task PublishAsync<T>(string topic, T payload, CancellationToken ct = default);
}

public interface IRealtimeNotificationService
{
    Task BroadcastTelemetryAsync(MachineTelemetryDto telemetry, CancellationToken ct = default);
    Task BroadcastMachineUpdatedAsync(MachineSummaryDto machine, CancellationToken ct = default);
    Task BroadcastAlarmAsync(AlarmDto alarm, CancellationToken ct = default);
    Task BroadcastEventAsync(MachineEventDto machineEvent, CancellationToken ct = default);
    Task BroadcastDashboardAsync(DashboardOverviewDto overview, CancellationToken ct = default);
}
