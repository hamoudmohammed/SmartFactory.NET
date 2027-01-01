using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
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

        using var doc = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal("Healthy", root.GetProperty("status").GetString());
        Assert.Equal("Healthy", root.GetProperty("checks").GetProperty("database").GetProperty("status").GetString());
        Assert.Equal("Disabled", root.GetProperty("checks").GetProperty("mqtt").GetProperty("status").GetString());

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

    [Fact]
    public async Task LoginEndpoint_RateLimiter_Returns429WhenLimitExceeded()
    {
        using var strictFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:LoginPermitLimit", "2");
            builder.UseSetting("RateLimiting:LoginWindowSeconds", "60");
        });
        using var client = strictFactory.CreateClient();

        var badLogin = new LoginRequest("operator", "WrongPassword!");
        var first = await client.PostAsJsonAsync("/api/auth/login", badLogin);
        var second = await client.PostAsJsonAsync("/api/auth/login", badLogin);
        var third = await client.PostAsJsonAsync("/api/auth/login", badLogin);

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task CorsPolicy_AllowsConfiguredOrigin_AndBlocksUntrustedOrigin()
    {
        using var client = factory.CreateClient();

        using var allowedReq = new HttpRequestMessage(HttpMethod.Get, "/health");
        allowedReq.Headers.Add("Origin", "https://trusted.smartfactory.local");
        var allowedResp = await client.SendAsync(allowedReq);
        Assert.True(allowedResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedValues));
        Assert.Contains("https://trusted.smartfactory.local", allowedValues);

        using var blockedReq = new HttpRequestMessage(HttpMethod.Get, "/health");
        blockedReq.Headers.Add("Origin", "https://untrusted.example.com");
        var blockedResp = await client.SendAsync(blockedReq);
        Assert.False(blockedResp.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task CsvExportEndpoints_AlarmsAndTelemetry_ReturnValidCsv()
    {
        using var adminClient = await CreateAuthenticatedClientAsync("admin", FactoryApiFactory.TestAdminPassword);
        var machines = await adminClient.GetFromJsonAsync<List<MachineSummaryDto>>("/api/machines", JsonOptions);
        var cnc = machines!.Single(m => m.Code == "CNC-01");

        // Ensure at least one alarm and telemetry record exist
        var faultResp = await adminClient.PostAsJsonAsync(
            $"/api/alarms/simulate-fault/{cnc.Id}",
            new SimulateFaultRequest("CSV_TEST_FAULT", "CSV export test fault"));
        faultResp.EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
        {
            var machineService = scope.ServiceProvider.GetRequiredService<IMachineService>();
            await machineService.IngestTelemetryAsync(new TelemetryMqttMessage(
                "CNC-01", DateTimeOffset.UtcNow, 48.5, 6.2, 3200, 1.4, 14.8,
                cnc.TotalProductionCount + 1, cnc.TotalOperatingHours + 0.05,
                MachineStatus.Running, true, false, false));
        }

        // Export alarms CSV
        var alarmsCsvResp = await adminClient.GetAsync($"/api/alarms/export?machineId={cnc.Id}");
        alarmsCsvResp.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", alarmsCsvResp.Content.Headers.ContentType?.MediaType);
        var alarmsCsv = await alarmsCsvResp.Content.ReadAsStringAsync();
        Assert.StartsWith("Id,MachineCode,MachineName,Code,", alarmsCsv);
        Assert.Contains("CSV_TEST_FAULT", alarmsCsv);

        // Export telemetry CSV
        var telemetryCsvResp = await adminClient.GetAsync($"/api/machines/{cnc.Id}/telemetry/export?limit=10");
        telemetryCsvResp.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", telemetryCsvResp.Content.Headers.ContentType?.MediaType);
        var telemetryCsv = await telemetryCsvResp.Content.ReadAsStringAsync();
        Assert.StartsWith("Id,MachineCode,Timestamp,Status,TemperatureC,", telemetryCsv);
        Assert.Contains("CNC-01", telemetryCsv);
        Assert.Contains("48.50", telemetryCsv);

        // Unknown machine telemetry export returns 404
        var missingResp = await adminClient.GetAsync($"/api/machines/{Guid.NewGuid()}/telemetry/export");
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);
    }

    [Fact]
    public async Task RootPath_RedirectsToSwagger_AndIncludesSecurityHeaders()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var resp = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        Assert.Equal("/swagger", resp.Headers.Location?.ToString());
        Assert.Equal("nosniff", resp.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", resp.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", resp.Headers.GetValues("Referrer-Policy").Single());
    }

    [Fact]
    public async Task ProtectedEndpoints_WithoutToken_Return401Unauthorized()
    {
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/machines")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/alarms/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/dashboard/overview")).StatusCode);
    }

    [Fact]
    public async Task GlobalExceptionMiddleware_ReturnsRfc7807ProblemDetailsWithTraceId()
    {
        using var adminClient = await CreateAuthenticatedClientAsync("admin", FactoryApiFactory.TestAdminPassword);

        // KeyNotFoundException -> 404 ProblemDetails
        var notFoundResp = await adminClient.PostAsJsonAsync(
            $"/api/alarms/simulate-fault/{Guid.NewGuid()}",
            new SimulateFaultRequest("OVERHEAT", "Non-existent machine test"));

        Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);
        Assert.Equal("application/problem+json", notFoundResp.Content.Headers.ContentType?.MediaType);

        using var notFoundDoc = JsonDocument.Parse(await notFoundResp.Content.ReadAsStringAsync());
        Assert.Equal(404, notFoundDoc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Resource not found", notFoundDoc.RootElement.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(notFoundDoc.RootElement.GetProperty("traceId").GetString()));

        // ArgumentException -> 400 ProblemDetails
        var badReqResp = await adminClient.PostAsJsonAsync("/api/production-orders", new CreateProductionOrderRequest(
            OrderNumber: "",
            ProductName: "Invalid Order",
            ProductSku: "SKU-ERR",
            MachineId: Guid.NewGuid(),
            TargetQuantity: 10,
            IdealCycleTimeSeconds: 5.0,
            PlannedProductionTimeMinutes: 10.0));

        Assert.Equal(HttpStatusCode.BadRequest, badReqResp.StatusCode);
        Assert.Equal("application/problem+json", badReqResp.Content.Headers.ContentType?.MediaType);

        using var badReqDoc = JsonDocument.Parse(await badReqResp.Content.ReadAsStringAsync());
        Assert.Equal(400, badReqDoc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Validation error", badReqDoc.RootElement.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(badReqDoc.RootElement.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task AuditLogsExportEndpoint_EnforcesAdminRoleAndReturnsCsv()
    {
        using var operatorClient = await CreateAuthenticatedClientAsync("operator", FactoryApiFactory.TestOperatorPassword);
        using var adminClient = await CreateAuthenticatedClientAsync("admin", FactoryApiFactory.TestAdminPassword);

        var forbiddenResp = await operatorClient.GetAsync("/api/dashboard/audit-logs/export");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        var csvResp = await adminClient.GetAsync("/api/dashboard/audit-logs/export?limit=25");
        csvResp.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", csvResp.Content.Headers.ContentType?.MediaType);

        var csv = await csvResp.Content.ReadAsStringAsync();
        Assert.StartsWith("Id,Timestamp,Username,Action,EntityType,EntityId,Details", csv);
    }

    [Fact]
    public async Task CorrelationIdMiddleware_GeneratesSanitizesAndPropagatesAcrossErrors()
    {
        using var client = factory.CreateClient();

        // 1. Generates correlation ID when absent
        var generatedResp = await client.GetAsync("/health");
        Assert.True(generatedResp.Headers.TryGetValues("X-Correlation-ID", out var generatedValues));
        Assert.False(string.IsNullOrWhiteSpace(generatedValues.Single()));

        // 2. Preserves valid caller-supplied correlation ID
        using var customReq = new HttpRequestMessage(HttpMethod.Get, "/health");
        customReq.Headers.Add("X-Correlation-ID", "trace-demo-2026.01");
        var customResp = await client.SendAsync(customReq);
        Assert.Equal("trace-demo-2026.01", customResp.Headers.GetValues("X-Correlation-ID").Single());

        // 3. Replaces invalid/unsafe caller-supplied header value
        using var unsafeReq = new HttpRequestMessage(HttpMethod.Get, "/health");
        unsafeReq.Headers.Add("X-Correlation-ID", "invalid header with spaces!");
        var unsafeResp = await client.SendAsync(unsafeReq);
        var sanitizedId = unsafeResp.Headers.GetValues("X-Correlation-ID").Single();
        Assert.NotEqual("invalid header with spaces!", sanitizedId);
        Assert.False(string.IsNullOrWhiteSpace(sanitizedId));

        // 4. Propagates correlation ID into RFC 7807 ProblemDetails on errors
        using var adminClient = await CreateAuthenticatedClientAsync("admin", FactoryApiFactory.TestAdminPassword);
        using var errReq = new HttpRequestMessage(HttpMethod.Post, $"/api/alarms/simulate-fault/{Guid.NewGuid()}")
        {
            Content = JsonContent.Create(new SimulateFaultRequest("OVERHEAT", "Correlation error trace test"))
        };
        errReq.Headers.Add("X-Correlation-ID", "err-corr-99");
        var errResp = await adminClient.SendAsync(errReq);

        Assert.Equal(HttpStatusCode.NotFound, errResp.StatusCode);
        Assert.Equal("err-corr-99", errResp.Headers.GetValues("X-Correlation-ID").Single());
        using var errDoc = JsonDocument.Parse(await errResp.Content.ReadAsStringAsync());
        Assert.Equal("err-corr-99", errDoc.RootElement.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task HealthLiveAndReadyProbes_ReturnExpectedPayloads()
    {
        using var client = factory.CreateClient();

        var liveResp = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, liveResp.StatusCode);
        using var liveDoc = JsonDocument.Parse(await liveResp.Content.ReadAsStringAsync());
        Assert.Equal("Alive", liveDoc.RootElement.GetProperty("status").GetString());

        var readyResp = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, readyResp.StatusCode);
        using var readyDoc = JsonDocument.Parse(await readyResp.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", readyDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Healthy", readyDoc.RootElement.GetProperty("checks").GetProperty("database").GetProperty("status").GetString());
    }

    [Fact]
    public async Task ResponseCompression_CompressesJsonAndCsvWhenGzipAccepted()
    {
        using var client = await CreateAuthenticatedClientAsync("admin", FactoryApiFactory.TestAdminPassword);

        using var jsonReq = new HttpRequestMessage(HttpMethod.Get, "/api/machines");
        jsonReq.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        var jsonResp = await client.SendAsync(jsonReq);
        jsonResp.EnsureSuccessStatusCode();
        Assert.Contains("gzip", jsonResp.Content.Headers.ContentEncoding);

        await using (var gzipStream = new GZipStream(await jsonResp.Content.ReadAsStreamAsync(), CompressionMode.Decompress))
        using (var reader = new StreamReader(gzipStream))
        {
            var body = await reader.ReadToEndAsync();
            Assert.Contains("CNC-01", body);
        }

        using var csvReq = new HttpRequestMessage(HttpMethod.Get, "/api/alarms/export");
        csvReq.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        var csvResp = await client.SendAsync(csvReq);
        csvResp.EnsureSuccessStatusCode();
        Assert.Contains("gzip", csvResp.Content.Headers.ContentEncoding);

        await using (var gzipStream = new GZipStream(await csvResp.Content.ReadAsStreamAsync(), CompressionMode.Decompress))
        using (var reader = new StreamReader(gzipStream))
        {
            var body = await reader.ReadToEndAsync();
            Assert.StartsWith("Id,MachineCode,MachineName,Code,", body);
        }
    }
}
