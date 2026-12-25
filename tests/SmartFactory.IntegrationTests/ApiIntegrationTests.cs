using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using SmartFactory.Application.Contracts.Mqtt;
using SmartFactory.Application.DTOs;
using SmartFactory.Application.Interfaces;
using SmartFactory.Domain.Enums;
using Xunit;

namespace SmartFactory.IntegrationTests;

public sealed class ApiIntegrationTests(FactoryApiFactory factory) : IClassFixture<FactoryApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string username, string password)
    {
        var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        loginResp.EnsureSuccessStatusCode();

        var login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        Assert.NotNull(login);
        Assert.False(string.IsNullOrWhiteSpace(login!.AccessToken));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    [Fact]
    public async Task HealthAndSwaggerEndpoints_ReturnSuccess()
    {
        var client = factory.CreateClient();

        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var swagger = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
    }

    [Fact]
    public async Task RoleBasedAccessControl_OperatorBlockedFromAdminEndpoints_AdminAllowed()
    {
        using var operatorClient = await CreateAuthenticatedClientAsync("operator", FactoryApiFactory.TestOperatorPassword);
        using var adminClient = await CreateAuthenticatedClientAsync("admin", FactoryApiFactory.TestAdminPassword);

        var opAuditResp = await operatorClient.GetAsync("/api/dashboard/audit-logs");
        Assert.Equal(HttpStatusCode.Forbidden, opAuditResp.StatusCode);

        var adminAuditResp = await adminClient.GetAsync("/api/dashboard/audit-logs");
        Assert.Equal(HttpStatusCode.OK, adminAuditResp.StatusCode);
    }

    [Fact]
    public async Task MachinesEndToEnd_CommandEmergencyStopInterlockAndRelease_Works()
    {
        using var client = await CreateAuthenticatedClientAsync("operator", FactoryApiFactory.TestOperatorPassword);

        var machines = await client.GetFromJsonAsync<List<MachineSummaryDto>>("/api/machines", JsonOptions);
        Assert.NotNull(machines);
        Assert.Equal(6, machines!.Count);

        var cnc = machines.Single(m => m.Code == "CNC-01");

        // Trigger Emergency Stop
        var eStopResp = await client.PostAsJsonAsync(
            $"/api/machines/{cnc.Id}/commands",
            new MachineCommandRequest(MachineCommandType.EmergencyStop, Notes: "Integration test E-Stop"));
        eStopResp.EnsureSuccessStatusCode();
        var eStopResult = await eStopResp.Content.ReadFromJsonAsync<CommandExecutionResultDto>(JsonOptions);
        Assert.True(eStopResult!.Succeeded);
        Assert.Equal(MachineStatus.EmergencyStop, eStopResult.CurrentStatus);

        // Attempt to start directly from EmergencyStop -> rejected by state machine
        var blockedStart = await client.PostAsJsonAsync(
            $"/api/machines/{cnc.Id}/commands",
            new MachineCommandRequest(MachineCommandType.Start));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedStart.StatusCode);

        // Release Emergency Stop -> returns to Idle
        var releaseResp = await client.PostAsJsonAsync(
            $"/api/machines/{cnc.Id}/commands",
            new MachineCommandRequest(MachineCommandType.ReleaseEmergencyStop));
        releaseResp.EnsureSuccessStatusCode();
        var releaseResult = await releaseResp.Content.ReadFromJsonAsync<CommandExecutionResultDto>(JsonOptions);
        Assert.True(releaseResult!.Succeeded);
        Assert.Equal(MachineStatus.Idle, releaseResult.CurrentStatus);
    }

    [Fact]
    public async Task ProductionOrderWorkflow_CreateAndRecordBatch_ComputesOee()
    {
        using var client = await CreateAuthenticatedClientAsync("operator", FactoryApiFactory.TestOperatorPassword);
        var machines = await client.GetFromJsonAsync<List<MachineSummaryDto>>("/api/machines", JsonOptions);
        var laser = machines!.Single(m => m.Code == "LASER-01");

        var orderNum = $"PO-IT-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var createResp = await client.PostAsJsonAsync("/api/production-orders", new CreateProductionOrderRequest(
            OrderNumber: orderNum,
            ProductName: "Integration Test Precision Plate",
            ProductSku: "SKU-IT-001",
            MachineId: laser.Id,
            TargetQuantity: 100,
            IdealCycleTimeSeconds: 12.0,
            PlannedProductionTimeMinutes: 30.0));

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<ProductionOrderDto>(JsonOptions);
        Assert.NotNull(created);

        var batchResp = await client.PostAsJsonAsync($"/api/production-orders/{created!.Id}/records",
            new RecordProductionBatchRequest(UnitsProduced: 50, UnitsRejected: 2, RunTimeMinutesDelta: 12.0, EnergyConsumedKwh: 6.5));
        batchResp.EnsureSuccessStatusCode();

        var updated = await batchResp.Content.ReadFromJsonAsync<ProductionOrderDto>(JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal(50, updated!.CompletedUnits);
        Assert.Equal(2, updated.RejectedUnits);
        Assert.Equal(48, updated.GoodUnits);
        Assert.Equal(50.0, updated.ProgressPercentage);
        Assert.True(updated.OeePercent > 0);
    }

    [Fact]
    public async Task AlarmsAndMaintenanceWorkflow_SimulateFaultAcknowledgeAndCompleteMaintenance_Works()
    {
        using var adminClient = await CreateAuthenticatedClientAsync("admin", FactoryApiFactory.TestAdminPassword);
        var machines = await adminClient.GetFromJsonAsync<List<MachineSummaryDto>>("/api/machines", JsonOptions);
        var pack = machines!.Single(m => m.Code == "PACK-01");

        // Simulate fault
        var faultResp = await adminClient.PostAsJsonAsync(
            $"/api/alarms/simulate-fault/{pack.Id}",
            new SimulateFaultRequest("VIBRATION_SPIKE", "Integration test simulated bearing spike"));
        faultResp.EnsureSuccessStatusCode();
        var alarm = await faultResp.Content.ReadFromJsonAsync<AlarmDto>(JsonOptions);
        Assert.Equal(AlarmSeverity.Critical, alarm!.Severity);
        Assert.Equal(AlarmStatus.Active, alarm.Status);

        // Acknowledge alarm
        var ackResp = await adminClient.PostAsync($"/api/alarms/{alarm.Id}/acknowledge", null);
        ackResp.EnsureSuccessStatusCode();
        var acked = await ackResp.Content.ReadFromJsonAsync<AlarmDto>(JsonOptions);
        Assert.Equal(AlarmStatus.Acknowledged, acked!.Status);
        Assert.Equal("admin", acked.AcknowledgedBy);

        // Resolve alarm
        var resResp = await adminClient.PostAsync($"/api/alarms/{alarm.Id}/resolve", null);
        resResp.EnsureSuccessStatusCode();
        var resolved = await resResp.Content.ReadFromJsonAsync<AlarmDto>(JsonOptions);
        Assert.Equal(AlarmStatus.Resolved, resolved!.Status);

        // Schedule and complete maintenance
        var schedResp = await adminClient.PostAsJsonAsync("/api/maintenance", new CreateMaintenanceRecordRequest(
            pack.Id, MaintenanceType.Inspection, "Vibration Sensor Inspection", "Check sensor mount", "T. Klein", DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(HttpStatusCode.Created, schedResp.StatusCode);
        var maint = await schedResp.Content.ReadFromJsonAsync<MaintenanceRecordDto>(JsonOptions);

        var compResp = await adminClient.PostAsJsonAsync($"/api/maintenance/{maint!.Id}/complete",
            new CompleteMaintenanceRequest("T. Klein", "Inspection passed"));
        compResp.EnsureSuccessStatusCode();
        var completed = await compResp.Content.ReadFromJsonAsync<MaintenanceRecordDto>(JsonOptions);
        Assert.Equal(MaintenanceStatus.Completed, completed!.Status);
    }

    [Fact]
    public async Task TelemetryIngestion_ExceedingWarningThreshold_GeneratesAndResolvesAlarm()
    {
        using var scope = factory.Services.CreateScope();
        var machineService = scope.ServiceProvider.GetRequiredService<IMachineService>();
        var alarmService = scope.ServiceProvider.GetRequiredService<IAlarmService>();

        var conv = await machineService.GetByCodeAsync("CONV-01");
        Assert.NotNull(conv);

        // Ingest warning-level temperature (CONV-01 warning = 60 C, critical = 75 C)
        await machineService.IngestTelemetryAsync(new TelemetryMqttMessage(
            "CONV-01", DateTimeOffset.UtcNow, 64.5, 6.0, 1450, 2.2, 10.0, conv!.TotalProductionCount + 1,
            conv.TotalOperatingHours + 0.01, MachineStatus.Warning, true, false, false));

        var alarmsAfterSpike = await alarmService.GetAlarmsAsync(AlarmStatus.Active, conv.Id);
        Assert.Contains(alarmsAfterSpike, a => a.Code == "TEMP_WARNING");

        // Ingest normalized temperature -> auto-resolves warning alarm
        await machineService.IngestTelemetryAsync(new TelemetryMqttMessage(
            "CONV-01", DateTimeOffset.UtcNow.AddSeconds(2), 42.0, 6.0, 1450, 2.0, 9.2, conv.TotalProductionCount + 2,
            conv.TotalOperatingHours + 0.02, MachineStatus.Running, true, false, false));

        var alarmsAfterRecovery = await alarmService.GetAlarmsAsync(AlarmStatus.Active, conv.Id);
        Assert.DoesNotContain(alarmsAfterRecovery, a => a.Code == "TEMP_WARNING");
    }
}
