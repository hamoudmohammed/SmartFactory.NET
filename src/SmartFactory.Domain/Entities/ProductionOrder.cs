using SmartFactory.Domain.Enums;

namespace SmartFactory.Domain.Entities;

public class ProductionOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OrderNumber { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string ProductSku { get; set; } = string.Empty;

    public Guid MachineId { get; set; }
    public Machine? Machine { get; set; }

    public int TargetQuantity { get; set; }
    public int CompletedUnits { get; set; }
    public int RejectedUnits { get; set; }

    public double IdealCycleTimeSeconds { get; set; } = 15.0;
    public double PlannedProductionTimeMinutes { get; set; } = 480.0;
    public double ActualRunTimeMinutes { get; set; }

    public ProductionOrderStatus Status { get; set; } = ProductionOrderStatus.Scheduled;
    public DateTimeOffset ScheduledStartAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ProductionRecord> ProductionRecords { get; set; } = [];

    public int GoodUnits => Math.Max(0, CompletedUnits - RejectedUnits);

    public double ProgressPercentage => TargetQuantity <= 0
        ? 0.0
        : Math.Min(100.0, Math.Round((double)CompletedUnits / TargetQuantity * 100.0, 2));

    public double ActualCycleTimeSeconds => CompletedUnits <= 0 || ActualRunTimeMinutes <= 0
        ? 0.0
        : Math.Round((ActualRunTimeMinutes * 60.0) / CompletedUnits, 2);
}

public class ProductionRecord
{
    public long Id { get; set; }
    public Guid ProductionOrderId { get; set; }
    public ProductionOrder? ProductionOrder { get; set; }

    public Guid MachineId { get; set; }
    public Machine? Machine { get; set; }

    public int UnitsProduced { get; set; }
    public int UnitsRejected { get; set; }
    public double CycleTimeSeconds { get; set; }
    public double EnergyConsumedKwh { get; set; }
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;
}
