using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using SmartFactory.Application.DTOs;
using SmartFactory.Domain.Enums;

namespace SmartFactory.Desktop.Services;

public sealed class FactoryApiClient
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string BaseUrl { get; private set; } = "http://localhost:5000";
    public string? AccessToken { get; private set; }

    public FactoryApiClient(HttpClient http)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromSeconds(15);
    }

    public void ConfigureBaseUrl(string url)
    {
        if (Uri.TryCreate(url.Trim().TrimEnd('/'), UriKind.Absolute, out var uri))
        {
            BaseUrl = uri.ToString().TrimEnd('/');
        }
    }

    public void SetBearerToken(string? token)
    {
        AccessToken = token;
        _http.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token);
    }

    private string BuildUrl(string relativePath) => $"{BaseUrl}/{relativePath.TrimStart('/')}";

    public async Task<LoginResponse?> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUrl("api/auth/login"), new LoginRequest(username, password), JsonOptions, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var login = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions, ct);
        if (login is not null)
        {
            SetBearerToken(login.AccessToken);
        }

        return login;
    }

    public Task<DashboardOverviewDto?> GetDashboardOverviewAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<DashboardOverviewDto>(BuildUrl("api/dashboard/overview"), JsonOptions, ct);

    public Task<AnalyticsSummaryDto?> GetAnalyticsAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<AnalyticsSummaryDto>(BuildUrl("api/dashboard/analytics"), JsonOptions, ct);

    public Task<List<AuditLogDto>?> GetAuditLogsAsync(int limit = 100, CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<AuditLogDto>>(BuildUrl($"api/dashboard/audit-logs?limit={limit}"), JsonOptions, ct);

    public async Task<string> ExportAuditLogsCsvAsync(int limit = 500, CancellationToken ct = default)
    {
        var resp = await _http.GetAsync(BuildUrl($"api/dashboard/audit-logs/export?limit={limit}"), ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public Task<List<MachineSummaryDto>?> GetMachinesAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<MachineSummaryDto>>(BuildUrl("api/machines"), JsonOptions, ct);

    public Task<MachineDetailDto?> GetMachineDetailAsync(Guid machineId, CancellationToken ct = default) =>
        _http.GetFromJsonAsync<MachineDetailDto>(BuildUrl($"api/machines/{machineId}"), JsonOptions, ct);

    public Task<List<MachineTelemetryDto>?> GetMachineTelemetryAsync(Guid machineId, int limit = 60, CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<MachineTelemetryDto>>(BuildUrl($"api/machines/{machineId}/telemetry?limit={limit}"), JsonOptions, ct);

    public async Task<string> ExportMachineTelemetryCsvAsync(Guid machineId, int limit = 500, CancellationToken ct = default)
    {
        var resp = await _http.GetAsync(BuildUrl($"api/machines/{machineId}/telemetry/export?limit={limit}"), ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public async Task<CommandExecutionResultDto?> SendMachineCommandAsync(Guid machineId, MachineCommandRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUrl($"api/machines/{machineId}/commands"), request, JsonOptions, ct);
        return await resp.Content.ReadFromJsonAsync<CommandExecutionResultDto>(JsonOptions, ct);
    }

    public async Task<MachineDetailDto?> UpdateParametersAsync(Guid machineId, UpdateMachineParametersRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PutAsJsonAsync(BuildUrl($"api/machines/{machineId}/parameters"), request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<MachineDetailDto>(JsonOptions, ct);
    }

    public async Task<MachineDetailDto?> UpdateThresholdsAsync(Guid machineId, UpdateThresholdsRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PutAsJsonAsync(BuildUrl($"api/machines/{machineId}/thresholds"), request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<MachineDetailDto>(JsonOptions, ct);
    }

    public Task<List<ProductionOrderDto>?> GetProductionOrdersAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<ProductionOrderDto>>(BuildUrl("api/production-orders"), JsonOptions, ct);

    public async Task<ProductionOrderDto?> CreateProductionOrderAsync(CreateProductionOrderRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUrl("api/production-orders"), request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<ProductionOrderDto>(JsonOptions, ct);
    }

    public async Task<ProductionOrderDto?> UpdateOrderStatusAsync(Guid orderId, ProductionOrderStatus status, CancellationToken ct = default)
    {
        var resp = await _http.PatchAsync(BuildUrl($"api/production-orders/{orderId}/status?status={status}"), null, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<ProductionOrderDto>(JsonOptions, ct);
    }

    public async Task<ProductionOrderDto?> RecordProductionBatchAsync(Guid orderId, RecordProductionBatchRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUrl($"api/production-orders/{orderId}/records"), request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<ProductionOrderDto>(JsonOptions, ct);
    }

    public Task<List<AlarmDto>?> GetAlarmsAsync(AlarmStatus? status = null, CancellationToken ct = default)
    {
        var path = status.HasValue ? $"api/alarms?status={status}" : "api/alarms";
        return _http.GetFromJsonAsync<List<AlarmDto>>(BuildUrl(path), JsonOptions, ct);
    }

    public async Task<string> ExportAlarmsCsvAsync(AlarmStatus? status = null, int limit = 500, CancellationToken ct = default)
    {
        var path = status.HasValue
            ? $"api/alarms/export?status={status}&limit={limit}"
            : $"api/alarms/export?limit={limit}";
        var resp = await _http.GetAsync(BuildUrl(path), ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public async Task<AlarmDto?> AcknowledgeAlarmAsync(Guid alarmId, CancellationToken ct = default)
    {
        var resp = await _http.PostAsync(BuildUrl($"api/alarms/{alarmId}/acknowledge"), null, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<AlarmDto>(JsonOptions, ct);
    }

    public async Task<AlarmDto?> ResolveAlarmAsync(Guid alarmId, CancellationToken ct = default)
    {
        var resp = await _http.PostAsync(BuildUrl($"api/alarms/{alarmId}/resolve"), null, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<AlarmDto>(JsonOptions, ct);
    }

    public async Task<AlarmDto?> SimulateFaultAsync(Guid machineId, SimulateFaultRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUrl($"api/alarms/simulate-fault/{machineId}"), request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<AlarmDto>(JsonOptions, ct);
    }

    public Task<List<MaintenanceRecordDto>?> GetMaintenanceRecordsAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<MaintenanceRecordDto>>(BuildUrl("api/maintenance"), JsonOptions, ct);

    public async Task<MaintenanceRecordDto?> ScheduleMaintenanceAsync(CreateMaintenanceRecordRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUrl("api/maintenance"), request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<MaintenanceRecordDto>(JsonOptions, ct);
    }

    public async Task<MaintenanceRecordDto?> CompleteMaintenanceAsync(Guid recordId, CompleteMaintenanceRequest request, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync(BuildUrl($"api/maintenance/{recordId}/complete"), request, JsonOptions, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<MaintenanceRecordDto>(JsonOptions, ct);
    }

    public Task<List<RuleAnomalyAlertDto>?> GetRuleAnomaliesAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<RuleAnomalyAlertDto>>(BuildUrl("api/maintenance/anomalies"), JsonOptions, ct);
}
