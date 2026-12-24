using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartFactory.Domain.Entities;

namespace SmartFactory.Infrastructure.Persistence.Configurations;

public sealed class MachineConfiguration : IEntityTypeConfiguration<Machine>
{
    public void Configure(EntityTypeBuilder<Machine> builder)
    {
        builder.ToTable("Machines");
        builder.HasKey(m => m.Id);

        builder.Property(m => m.Code).IsRequired().HasMaxLength(32);
        builder.Property(m => m.Name).IsRequired().HasMaxLength(120);
        builder.Property(m => m.Location).IsRequired().HasMaxLength(120);
        builder.Property(m => m.Type).HasConversion<string>().HasMaxLength(32);
        builder.Property(m => m.Status).HasConversion<string>().HasMaxLength(32);

        builder.HasIndex(m => m.Code).IsUnique();
        builder.HasIndex(m => m.Status);
    }
}

public sealed class MachineTelemetryConfiguration : IEntityTypeConfiguration<MachineTelemetry>
{
    public void Configure(EntityTypeBuilder<MachineTelemetry> builder)
    {
        builder.ToTable("MachineTelemetry");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedOnAdd();
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(32);

        builder.HasOne(t => t.Machine)
            .WithMany(m => m.TelemetryRecords)
            .HasForeignKey(t => t.MachineId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(t => new { t.MachineId, t.Timestamp });
        builder.HasIndex(t => t.Timestamp);
    }
}

public sealed class MachineEventConfiguration : IEntityTypeConfiguration<MachineEvent>
{
    public void Configure(EntityTypeBuilder<MachineEvent> builder)
    {
        builder.ToTable("MachineEvents");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedOnAdd();
        builder.Property(e => e.EventType).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.PreviousStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.NewStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.Message).IsRequired().HasMaxLength(500);
        builder.Property(e => e.TriggeredBy).HasMaxLength(100);

        builder.HasOne(e => e.Machine)
            .WithMany(m => m.Events)
            .HasForeignKey(e => e.MachineId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => new { e.MachineId, e.Timestamp });
        builder.HasIndex(e => e.Timestamp);
    }
}

public sealed class ProductionOrderConfiguration : IEntityTypeConfiguration<ProductionOrder>
{
    public void Configure(EntityTypeBuilder<ProductionOrder> builder)
    {
        builder.ToTable("ProductionOrders");
        builder.HasKey(o => o.Id);

        builder.Property(o => o.OrderNumber).IsRequired().HasMaxLength(40);
        builder.Property(o => o.ProductName).IsRequired().HasMaxLength(160);
        builder.Property(o => o.ProductSku).IsRequired().HasMaxLength(64);
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(32);

        builder.HasOne(o => o.Machine)
            .WithMany(m => m.ProductionOrders)
            .HasForeignKey(o => o.MachineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(o => o.OrderNumber).IsUnique();
        builder.HasIndex(o => new { o.MachineId, o.Status });
    }
}

public sealed class ProductionRecordConfiguration : IEntityTypeConfiguration<ProductionRecord>
{
    public void Configure(EntityTypeBuilder<ProductionRecord> builder)
    {
        builder.ToTable("ProductionRecords");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedOnAdd();

        builder.HasOne(r => r.ProductionOrder)
            .WithMany(o => o.ProductionRecords)
            .HasForeignKey(r => r.ProductionOrderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(r => r.Machine)
            .WithMany()
            .HasForeignKey(r => r.MachineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.ProductionOrderId, r.RecordedAt });
        builder.HasIndex(r => new { r.MachineId, r.RecordedAt });
    }
}

public sealed class AlarmConfiguration : IEntityTypeConfiguration<Alarm>
{
    public void Configure(EntityTypeBuilder<Alarm> builder)
    {
        builder.ToTable("Alarms");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.Code).IsRequired().HasMaxLength(64);
        builder.Property(a => a.ParameterName).IsRequired().HasMaxLength(64);
        builder.Property(a => a.Title).IsRequired().HasMaxLength(160);
        builder.Property(a => a.Description).IsRequired().HasMaxLength(600);
        builder.Property(a => a.Severity).HasConversion<string>().HasMaxLength(32);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(a => a.AcknowledgedBy).HasMaxLength(100);

        builder.HasOne(a => a.Machine)
            .WithMany(m => m.Alarms)
            .HasForeignKey(a => a.MachineId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(a => new { a.MachineId, a.Status });
        builder.HasIndex(a => a.TriggeredAt);
    }
}

public sealed class MaintenanceRecordConfiguration : IEntityTypeConfiguration<MaintenanceRecord>
{
    public void Configure(EntityTypeBuilder<MaintenanceRecord> builder)
    {
        builder.ToTable("MaintenanceRecords");
        builder.HasKey(r => r.Id);

        builder.Property(r => r.Type).HasConversion<string>().HasMaxLength(32);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(r => r.Title).IsRequired().HasMaxLength(160);
        builder.Property(r => r.Description).IsRequired().HasMaxLength(600);
        builder.Property(r => r.TechnicianName).IsRequired().HasMaxLength(120);
        builder.Property(r => r.Notes).HasMaxLength(1000);

        builder.HasOne(r => r.Machine)
            .WithMany(m => m.MaintenanceRecords)
            .HasForeignKey(r => r.MachineId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => new { r.MachineId, r.ScheduledDate });
        builder.HasIndex(r => r.Status);
    }
}

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");
        builder.HasKey(u => u.Id);

        builder.Property(u => u.Username).IsRequired().HasMaxLength(64);
        builder.Property(u => u.FullName).IsRequired().HasMaxLength(120);
        builder.Property(u => u.Email).IsRequired().HasMaxLength(160);
        builder.Property(u => u.PasswordHash).IsRequired().HasMaxLength(256);
        builder.Property(u => u.Role).HasConversion<string>().HasMaxLength(32);

        builder.HasIndex(u => u.Username).IsUnique();
        builder.HasIndex(u => u.Email).IsUnique();
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedOnAdd();

        builder.Property(a => a.Username).IsRequired().HasMaxLength(64);
        builder.Property(a => a.Action).IsRequired().HasMaxLength(120);
        builder.Property(a => a.EntityType).IsRequired().HasMaxLength(64);
        builder.Property(a => a.EntityId).IsRequired().HasMaxLength(64);
        builder.Property(a => a.Details).HasMaxLength(1000);

        builder.HasOne(a => a.User)
            .WithMany()
            .HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(a => a.Timestamp);
        builder.HasIndex(a => a.EntityType);
    }
}
