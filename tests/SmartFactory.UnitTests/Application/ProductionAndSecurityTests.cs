using Microsoft.Extensions.Options;
using SmartFactory.Application.Services;
using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;
using SmartFactory.Domain.Services;
using SmartFactory.Infrastructure.Security;
using Xunit;

namespace SmartFactory.UnitTests.Application;

public class ProductionAndSecurityTests
{
    [Fact]
    public void ProductionOrder_ProgressAndCycleTime_ComputeAccurately()
    {
        var order = new ProductionOrder
        {
            TargetQuantity = 500,
            CompletedUnits = 250,
            RejectedUnits = 10,
            ActualRunTimeMinutes = 50.0,
            IdealCycleTimeSeconds = 10.0
        };

        Assert.Equal(240, order.GoodUnits);
        Assert.Equal(50.0, order.ProgressPercentage);
        Assert.Equal(12.0, order.ActualCycleTimeSeconds);
    }

    [Fact]
    public void OeeCalculator_PerformanceAndQualityClampedTo100Percent()
    {
        var metrics = OeeCalculator.Calculate(
            plannedProductionTimeMinutes: 60,
            actualRunTimeMinutes: 70, // Over planned -> clamped to 100%
            idealCycleTimeSeconds: 20,
            totalUnitsProduced: 500,  // Faster than ideal -> clamped to 100%
            rejectedUnits: 0);

        Assert.Equal(100.0, metrics.AvailabilityPercent);
        Assert.Equal(100.0, metrics.PerformancePercent);
        Assert.Equal(100.0, metrics.QualityPercent);
        Assert.Equal(100.0, metrics.OeePercent);
    }

    [Fact]
    public void RuleBasedAnomalyDetector_DetectsPressureInstabilityAndLowRpmHighVibration()
    {
        var machine = new Machine
        {
            Code = "PRESS-01",
            TargetRpm = 2000,
            TargetPressureBar = 200,
            WarningVibrationMmS = 8.0
        };

        var now = DateTimeOffset.UtcNow;
        var pressures = new[] { 170.0, 215.0, 175.0, 220.0, 180.0 }; // 50 bar spread = 25% of 200 bar
        var samples = pressures.Select((p, idx) => new MachineTelemetry
        {
            Timestamp = now.AddSeconds(idx * 5),
            Status = MachineStatus.Running,
            TemperatureC = 60.0,
            PressureBar = p,
            MotorSpeedRpm = 700,      // < 45% of 2000 RPM
            VibrationMmS = 6.5,       // >= 75% of 8.0 mm/s warning limit
            PowerConsumptionKw = 30.0
        }).ToList();

        var alerts = RuleBasedAnomalyDetector.Analyze(machine, samples);

        Assert.Contains(alerts, a => a.RuleCode == "RULE_PRESSURE_INSTABILITY");
        Assert.Contains(alerts, a => a.RuleCode == "RULE_LOW_RPM_HIGH_VIBRATION");
    }

    [Fact]
    public void JwtTokenGenerator_RequiresStrongKeyAndIssuesValidToken()
    {
        var weakGen = new JwtTokenGenerator(Options.Create(new JwtOptions { SecretKey = "short" }));
        var user = new User
        {
            Username = "admin",
            FullName = "Admin User",
            Email = "admin@smartfactory.local",
            Role = UserRole.Administrator
        };

        Assert.Throws<InvalidOperationException>(() => weakGen.Generate(user));

        var strongGen = new JwtTokenGenerator(Options.Create(new JwtOptions
        {
            SecretKey = "VeryStrongPortfolioUnitTestSigningKey_2026_SmartFactory!",
            Issuer = "SmartFactory.Api",
            Audience = "SmartFactory.Clients",
            ExpirationMinutes = 120
        }));

        var (token, expiresAt) = strongGen.Generate(user);
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.True(expiresAt > DateTimeOffset.UtcNow.AddMinutes(100));
    }
}
