using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartFactory.Domain.Entities;
using SmartFactory.Domain.Enums;
using SmartFactory.Infrastructure.Security;

namespace SmartFactory.Infrastructure.Persistence;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(
        SmartFactoryDbContext db,
        SeedUsersOptions? seedUsersOptions = null,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        if (!await db.Users.AnyAsync(ct))
        {
            var adminPassword = ResolveSeedPassword(
                seedUsersOptions?.AdminPassword,
                "SMARTFACTORY_SEED_ADMIN_PASSWORD",
                "admin",
                logger);
            var operatorPassword = ResolveSeedPassword(
                seedUsersOptions?.OperatorPassword,
                "SMARTFACTORY_SEED_OPERATOR_PASSWORD",
                "operator",
                logger);

            var users = new List<User>();

            if (!string.IsNullOrWhiteSpace(adminPassword))
            {
                users.Add(new User
                {
                    Id = Guid.Parse("11111111-1111-1111-1111-111111111101"),
                    Username = "admin",
                    FullName = "Factory System Administrator",
                    Email = "admin@smartfactory.local",
                    PasswordHash = PasswordHasher.Hash(adminPassword),
                    Role = UserRole.Administrator,
                    IsActive = true,
                    CreatedAt = now
                });
            }

            if (!string.IsNullOrWhiteSpace(operatorPassword))
            {
                users.Add(new User
                {
                    Id = Guid.Parse("11111111-1111-1111-1111-111111111102"),
                    Username = "operator",
                    FullName = "Shift Line Operator",
                    Email = "operator@smartfactory.local",
                    PasswordHash = PasswordHasher.Hash(operatorPassword),
                    Role = UserRole.Operator,
                    IsActive = true,
                    CreatedAt = now
                });
            }

            if (users.Count > 0)
            {
                db.Users.AddRange(users);
                await db.SaveChangesAsync(ct);
            }
        }

        if (!await db.Machines.AnyAsync(ct))
        {
            var machines = CreateDefaultMachines(now);
            db.Machines.AddRange(machines);
            await db.SaveChangesAsync(ct);

            var orders = CreateInitialProductionOrders(machines, now);
            db.ProductionOrders.AddRange(orders);

            var maintenance = CreateInitialMaintenanceRecords(machines, now);
            db.MaintenanceRecords.AddRange(maintenance);

            var telemetry = CreateInitialTelemetryHistory(machines, now);
            db.MachineTelemetry.AddRange(telemetry);

            var events = machines.Select(m => new MachineEvent
            {
                MachineId = m.Id,
                EventType = MachineEventType.StateChanged,
                PreviousStatus = MachineStatus.Idle,
                NewStatus = m.Status,
                Message = $"Initial simulated state synchronized: {m.Status}.",
                TriggeredBy = "SystemSeeder",
                Timestamp = now.AddMinutes(-15)
            }).ToList();
            db.MachineEvents.AddRange(events);

            // Seed one active warning alarm on the Hydraulic Press to demonstrate alarm center immediately
            var press = machines.First(m => m.Code == "PRESS-01");
            db.Alarms.Add(new Alarm
            {
                MachineId = press.Id,
                Code = "TEMP_WARNING",
                ParameterName = "TemperatureC",
                Title = "Elevated Hydraulic Oil Temperature",
                Description = "Simulated hydraulic oil temperature reached 76.4 °C (warning threshold: 75.0 °C).",
                Severity = AlarmSeverity.Warning,
                Status = AlarmStatus.Active,
                MeasuredValue = 76.4,
                ThresholdValue = press.WarningTemperatureC,
                TriggeredAt = now.AddMinutes(-8)
            });

            await db.SaveChangesAsync(ct);
            logger?.LogInformation("Seeded {MachineCount} simulated machines, {OrderCount} production orders, and baseline telemetry.",
                machines.Count, orders.Count);
        }
    }

    private static string? ResolveSeedPassword(string? configured, string envVarName, string username, ILogger? logger)
    {
        var value = configured ?? Environment.GetEnvironmentVariable(envVarName);
        if (string.IsNullOrWhiteSpace(value))
        {
            logger?.LogWarning(
                "No seed password configured for demo account '{Username}' (set environment variable {EnvVar}). Account will not be seeded automatically.",
                username,
                envVarName);
            return null;
        }

        return value;
    }

    private static List<Machine> CreateDefaultMachines(DateTimeOffset now) =>
    [
        new Machine
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222201"),
            Code = "CNC-01",
            Name = "5-Axis CNC Milling Center",
            Type = MachineType.CncMilling,
            Location = "Hall A - Bay 1",
            Status = MachineStatus.Running,
            TargetRpm = 12000,
            TargetPressureBar = 8.5,
            IdealCycleTimeSeconds = 18.0,
            WarningTemperatureC = 72.0,
            CriticalTemperatureC = 88.0,
            WarningPressureBar = 12.0,
            CriticalPressureBar = 15.0,
            WarningVibrationMmS = 5.5,
            CriticalVibrationMmS = 8.5,
            WarningPowerKw = 32.0,
            CriticalPowerKw = 42.0,
            TotalOperatingHours = 1245.5,
            MaintenanceIntervalHours = 250.0,
            LastMaintenanceHours = 1050.0,
            TotalProductionCount = 4820,
            LastTemperatureC = 58.4,
            LastPressureBar = 8.4,
            LastMotorSpeedRpm = 11940,
            LastVibrationMmS = 2.8,
            LastPowerConsumptionKw = 24.6,
            LastTelemetryAt = now,
            CreatedAt = now.AddDays(-60),
            UpdatedAt = now
        },
        new Machine
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222202"),
            Code = "LASER-01",
            Name = "Fiber Laser Cutter 6kW",
            Type = MachineType.LaserCutting,
            Location = "Hall A - Bay 2",
            Status = MachineStatus.Running,
            TargetRpm = 4500,
            TargetPressureBar = 16.0,
            IdealCycleTimeSeconds = 12.0,
            WarningTemperatureC = 68.0,
            CriticalTemperatureC = 82.0,
            WarningPressureBar = 20.0,
            CriticalPressureBar = 24.0,
            WarningVibrationMmS = 4.2,
            CriticalVibrationMmS = 7.0,
            WarningPowerKw = 38.0,
            CriticalPowerKw = 48.0,
            TotalOperatingHours = 982.0,
            MaintenanceIntervalHours = 200.0,
            LastMaintenanceHours = 820.0,
            TotalProductionCount = 6190,
            LastTemperatureC = 54.2,
            LastPressureBar = 15.8,
            LastMotorSpeedRpm = 4480,
            LastVibrationMmS = 1.9,
            LastPowerConsumptionKw = 31.4,
            LastTelemetryAt = now,
            CreatedAt = now.AddDays(-60),
            UpdatedAt = now
        },
        new Machine
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222203"),
            Code = "PRESS-01",
            Name = "Hydraulic Forming Press 400T",
            Type = MachineType.HydraulicPress,
            Location = "Hall B - Bay 1",
            Status = MachineStatus.Warning,
            TargetRpm = 1800,
            TargetPressureBar = 195.0,
            IdealCycleTimeSeconds = 10.0,
            WarningTemperatureC = 75.0,
            CriticalTemperatureC = 92.0,
            WarningPressureBar = 225.0,
            CriticalPressureBar = 260.0,
            WarningVibrationMmS = 8.0,
            CriticalVibrationMmS = 12.0,
            WarningPowerKw = 52.0,
            CriticalPowerKw = 68.0,
            TotalOperatingHours = 1612.0,
            MaintenanceIntervalHours = 300.0,
            LastMaintenanceHours = 1300.0, // Due for maintenance!
            TotalProductionCount = 9340,
            LastTemperatureC = 76.4,
            LastPressureBar = 198.2,
            LastMotorSpeedRpm = 1785,
            LastVibrationMmS = 6.2,
            LastPowerConsumptionKw = 44.8,
            LastTelemetryAt = now,
            CreatedAt = now.AddDays(-60),
            UpdatedAt = now
        },
        new Machine
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222204"),
            Code = "CONV-01",
            Name = "Main Assembly Conveyor",
            Type = MachineType.ConveyorBelt,
            Location = "Hall B - Line 1",
            Status = MachineStatus.Running,
            TargetRpm = 1450,
            TargetPressureBar = 6.0,
            IdealCycleTimeSeconds = 6.0,
            WarningTemperatureC = 60.0,
            CriticalTemperatureC = 75.0,
            WarningPressureBar = 9.0,
            CriticalPressureBar = 11.0,
            WarningVibrationMmS = 5.0,
            CriticalVibrationMmS = 8.0,
            WarningPowerKw = 14.0,
            CriticalPowerKw = 18.0,
            TotalOperatingHours = 2140.0,
            MaintenanceIntervalHours = 400.0,
            LastMaintenanceHours = 1900.0,
            TotalProductionCount = 15210,
            LastTemperatureC = 41.5,
            LastPressureBar = 5.9,
            LastMotorSpeedRpm = 1448,
            LastVibrationMmS = 2.1,
            LastPowerConsumptionKw = 9.2,
            LastTelemetryAt = now,
            CreatedAt = now.AddDays(-60),
            UpdatedAt = now
        },
        new Machine
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222205"),
            Code = "ROBOT-01",
            Name = "6-Axis Articulated Welding Robot",
            Type = MachineType.RoboticArm,
            Location = "Hall B - Cell 3",
            Status = MachineStatus.Running,
            TargetRpm = 3200,
            TargetPressureBar = 7.0,
            IdealCycleTimeSeconds = 14.0,
            WarningTemperatureC = 65.0,
            CriticalTemperatureC = 80.0,
            WarningPressureBar = 10.0,
            CriticalPressureBar = 13.0,
            WarningVibrationMmS = 4.5,
            CriticalVibrationMmS = 7.5,
            WarningPowerKw = 22.0,
            CriticalPowerKw = 30.0,
            TotalOperatingHours = 1105.0,
            MaintenanceIntervalHours = 250.0,
            LastMaintenanceHours = 950.0,
            TotalProductionCount = 5410,
            LastTemperatureC = 49.8,
            LastPressureBar = 6.9,
            LastMotorSpeedRpm = 3190,
            LastVibrationMmS = 2.4,
            LastPowerConsumptionKw = 16.5,
            LastTelemetryAt = now,
            CreatedAt = now.AddDays(-60),
            UpdatedAt = now
        },
        new Machine
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222206"),
            Code = "PACK-01",
            Name = "Automated End-of-Line Packager",
            Type = MachineType.PackagingMachine,
            Location = "Hall C - Dispatch",
            Status = MachineStatus.Idle,
            TargetRpm = 2400,
            TargetPressureBar = 6.5,
            IdealCycleTimeSeconds = 8.0,
            WarningTemperatureC = 58.0,
            CriticalTemperatureC = 72.0,
            WarningPressureBar = 9.5,
            CriticalPressureBar = 12.0,
            WarningVibrationMmS = 5.0,
            CriticalVibrationMmS = 8.0,
            WarningPowerKw = 16.0,
            CriticalPowerKw = 22.0,
            TotalOperatingHours = 860.0,
            MaintenanceIntervalHours = 250.0,
            LastMaintenanceHours = 720.0,
            TotalProductionCount = 8730,
            LastTemperatureC = 26.5,
            LastPressureBar = 0.2,
            LastMotorSpeedRpm = 0,
            LastVibrationMmS = 0.2,
            LastPowerConsumptionKw = 0.9,
            LastTelemetryAt = now,
            CreatedAt = now.AddDays(-60),
            UpdatedAt = now
        }
    ];

    private static List<ProductionOrder> CreateInitialProductionOrders(List<Machine> machines, DateTimeOffset now)
    {
        var cnc = machines.First(m => m.Code == "CNC-01");
        var laser = machines.First(m => m.Code == "LASER-01");
        var press = machines.First(m => m.Code == "PRESS-01");
        var robot = machines.First(m => m.Code == "ROBOT-01");
        var pack = machines.First(m => m.Code == "PACK-01");

        return
        [
            new ProductionOrder
            {
                OrderNumber = "PO-2026-1001",
                ProductName = "Precision Aluminum Gearbox Housing",
                ProductSku = "SKU-GBX-440",
                MachineId = cnc.Id,
                TargetQuantity = 500,
                CompletedUnits = 342,
                RejectedUnits = 7,
                IdealCycleTimeSeconds = 18.0,
                PlannedProductionTimeMinutes = 240.0,
                ActualRunTimeMinutes = 198.0,
                Status = ProductionOrderStatus.InProgress,
                ScheduledStartAt = now.AddHours(-4),
                StartedAt = now.AddHours(-3.5),
                CreatedAt = now.AddDays(-1)
            },
            new ProductionOrder
            {
                OrderNumber = "PO-2026-1002",
                ProductName = "Laser-Cut Stainless Chassis Panel",
                ProductSku = "SKU-CHS-812",
                MachineId = laser.Id,
                TargetQuantity = 800,
                CompletedUnits = 615,
                RejectedUnits = 11,
                IdealCycleTimeSeconds = 12.0,
                PlannedProductionTimeMinutes = 240.0,
                ActualRunTimeMinutes = 210.0,
                Status = ProductionOrderStatus.InProgress,
                ScheduledStartAt = now.AddHours(-4),
                StartedAt = now.AddHours(-3.8),
                CreatedAt = now.AddDays(-1)
            },
            new ProductionOrder
            {
                OrderNumber = "PO-2026-1003",
                ProductName = "Stamped Heavy-Duty Mounting Bracket",
                ProductSku = "SKU-BRK-205",
                MachineId = press.Id,
                TargetQuantity = 1000,
                CompletedUnits = 740,
                RejectedUnits = 22,
                IdealCycleTimeSeconds = 10.0,
                PlannedProductionTimeMinutes = 240.0,
                ActualRunTimeMinutes = 185.0,
                Status = ProductionOrderStatus.InProgress,
                ScheduledStartAt = now.AddHours(-3.5),
                StartedAt = now.AddHours(-3.2),
                CreatedAt = now.AddDays(-1)
            },
            new ProductionOrder
            {
                OrderNumber = "PO-2026-1004",
                ProductName = "Welded Sensor Manifold Subassembly",
                ProductSku = "SKU-MNF-310",
                MachineId = robot.Id,
                TargetQuantity = 400,
                CompletedUnits = 400,
                RejectedUnits = 6,
                IdealCycleTimeSeconds = 14.0,
                PlannedProductionTimeMinutes = 120.0,
                ActualRunTimeMinutes = 108.0,
                Status = ProductionOrderStatus.Completed,
                ScheduledStartAt = now.AddHours(-7),
                StartedAt = now.AddHours(-6.8),
                CompletedAt = now.AddHours(-4.8),
                CreatedAt = now.AddDays(-2)
            },
            new ProductionOrder
            {
                OrderNumber = "PO-2026-1005",
                ProductName = "Export Sealed Industrial Pack",
                ProductSku = "SKU-PKG-901",
                MachineId = pack.Id,
                TargetQuantity = 600,
                CompletedUnits = 0,
                RejectedUnits = 0,
                IdealCycleTimeSeconds = 8.0,
                PlannedProductionTimeMinutes = 180.0,
                ActualRunTimeMinutes = 0.0,
                Status = ProductionOrderStatus.Scheduled,
                ScheduledStartAt = now.AddHours(1),
                CreatedAt = now.AddHours(-2)
            }
        ];
    }

    private static List<MaintenanceRecord> CreateInitialMaintenanceRecords(List<Machine> machines, DateTimeOffset now)
    {
        var cnc = machines.First(m => m.Code == "CNC-01");
        var press = machines.First(m => m.Code == "PRESS-01");
        var laser = machines.First(m => m.Code == "LASER-01");

        return
        [
            new MaintenanceRecord
            {
                MachineId = press.Id,
                Type = MaintenanceType.Preventive,
                Status = MaintenanceStatus.Overdue,
                Title = "Hydraulic Oil Filter & Seal Inspection",
                Description = "300-hour preventive hydraulic fluid filtration check and high-pressure seal inspection.",
                TechnicianName = "M. Weber",
                MachineHoursAtService = press.TotalOperatingHours,
                NextDueAtHours = 1600.0,
                ScheduledDate = now.AddDays(-1),
                Notes = "Prioritize after current forming batch completes."
            },
            new MaintenanceRecord
            {
                MachineId = cnc.Id,
                Type = MaintenanceType.Calibration,
                Status = MaintenanceStatus.Scheduled,
                Title = "5-Axis Spindle Runout Calibration",
                Description = "Verify spindle bearing clearance and thermal compensation table.",
                TechnicianName = "K. Richter",
                MachineHoursAtService = cnc.TotalOperatingHours,
                NextDueAtHours = 1300.0,
                ScheduledDate = now.AddDays(3)
            },
            new MaintenanceRecord
            {
                MachineId = laser.Id,
                Type = MaintenanceType.Inspection,
                Status = MaintenanceStatus.Completed,
                Title = "Optics Cleaning & Assist Gas Check",
                Description = "Cleaned protective lens and calibrated nitrogen assist pressure regulator.",
                TechnicianName = "S. Hoffmann",
                MachineHoursAtService = 820.0,
                NextDueAtHours = 1020.0,
                ScheduledDate = now.AddDays(-14),
                CompletedDate = now.AddDays(-14).AddHours(2),
                Notes = "Beam alignment verified within +/- 0.02 mm tolerance."
            }
        ];
    }

    private static List<MachineTelemetry> CreateInitialTelemetryHistory(List<Machine> machines, DateTimeOffset now)
    {
        var records = new List<MachineTelemetry>();
        var rng = new Random(42);

        foreach (var machine in machines)
        {
            for (var i = 20; i >= 1; i--)
            {
                var factor = machine.Status == MachineStatus.Idle ? 0.0 : 1.0;
                records.Add(new MachineTelemetry
                {
                    MachineId = machine.Id,
                    Timestamp = now.AddMinutes(-i),
                    TemperatureC = Math.Round(machine.LastTemperatureC + (rng.NextDouble() - 0.5) * 2.4, 2),
                    PressureBar = Math.Round(Math.Max(0, machine.LastPressureBar + (rng.NextDouble() - 0.5) * 1.5 * factor), 2),
                    MotorSpeedRpm = Math.Round(Math.Max(0, machine.LastMotorSpeedRpm + (rng.NextDouble() - 0.5) * 60 * factor), 1),
                    VibrationMmS = Math.Round(Math.Max(0.1, machine.LastVibrationMmS + (rng.NextDouble() - 0.5) * 0.4), 2),
                    PowerConsumptionKw = Math.Round(Math.Max(0.4, machine.LastPowerConsumptionKw + (rng.NextDouble() - 0.5) * 1.8), 2),
                    ProductionCount = Math.Max(0, machine.TotalProductionCount - (i * (machine.Status == MachineStatus.Idle ? 0 : 2))),
                    OperatingTimeHours = Math.Round(Math.Max(0, machine.TotalOperatingHours - (i / 60.0)), 3),
                    Status = machine.Status
                });
            }
        }

        return records;
    }
}
