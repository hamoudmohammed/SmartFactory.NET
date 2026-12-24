using Microsoft.EntityFrameworkCore;
using SmartFactory.Domain.Entities;

namespace SmartFactory.Infrastructure.Persistence;

public class SmartFactoryDbContext(DbContextOptions<SmartFactoryDbContext> options) : DbContext(options)
{
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<MachineTelemetry> MachineTelemetry => Set<MachineTelemetry>();
    public DbSet<MachineEvent> MachineEvents => Set<MachineEvent>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<ProductionRecord> ProductionRecords => Set<ProductionRecord>();
    public DbSet<Alarm> Alarms => Set<Alarm>();
    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();
    public DbSet<User> Users => Set<User>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SmartFactoryDbContext).Assembly);
    }
}
