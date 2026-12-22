using Microsoft.EntityFrameworkCore;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Data;

public sealed class SimulatorDbContext(DbContextOptions<SimulatorDbContext> options) : DbContext(options)
{
    public DbSet<DeviceDefinition> Devices => Set<DeviceDefinition>();
    public DbSet<SubscriptionSettings> Subscriptions => Set<SubscriptionSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeviceDefinition>(device =>
        {
            device.ToTable("Devices");
            device.HasKey(entity => entity.Id);
            device.Ignore(entity => entity.Hostname);
            device.Ignore(entity => entity.ActivationKey);
            device.Property(entity => entity.Name).HasMaxLength(80).IsRequired();
            device.Property(entity => entity.Transport).HasConversion<string>().HasMaxLength(32);
            device.Property(entity => entity.CloudDeviceId).HasMaxLength(128);
            device.Property(entity => entity.CollectionName).HasMaxLength(80).IsRequired();
            device.Property(entity => entity.OrderNumber).HasMaxLength(40);
            device.Property(entity => entity.FirmwareVersion).HasMaxLength(40);

            device.OwnsMany(entity => entity.Tags, tag =>
            {
                tag.ToTable("Tags");
                tag.WithOwner().HasForeignKey("DeviceDefinitionId");
                tag.HasKey("Id");
                tag.Property<int>("Id").ValueGeneratedOnAdd();
                tag.Property(entity => entity.Name).HasMaxLength(64).IsRequired();
                tag.Property(entity => entity.Unit).HasMaxLength(24);
                tag.Property(entity => entity.ValueType).HasConversion<string>().HasMaxLength(16);
                tag.Property(entity => entity.Signal).HasConversion<string>().HasMaxLength(32);
                tag.Property(entity => entity.TextValue).HasMaxLength(512);
            });
        });

        modelBuilder.Entity<SubscriptionSettings>(subscription =>
        {
            subscription.ToTable("Subscriptions");
            subscription.HasKey(entity => entity.Id);
            subscription.Property(entity => entity.Hostname).HasMaxLength(253).IsRequired();
        });
    }
}
