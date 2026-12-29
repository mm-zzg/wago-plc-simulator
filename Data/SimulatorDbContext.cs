using Microsoft.EntityFrameworkCore;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Data;

public sealed class SimulatorDbContext(DbContextOptions<SimulatorDbContext> options) : DbContext(options)
{
    public DbSet<ServerNodeDefinition> Nodes => Set<ServerNodeDefinition>();
    public DbSet<DeviceDefinition> Devices => Set<DeviceDefinition>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ServerNodeDefinition>(node =>
        {
            node.ToTable("Nodes");
            node.HasKey(entity => entity.Id);
            node.Property(entity => entity.Transport).HasConversion<string>().HasMaxLength(32);
            node.Property(entity => entity.Hostname).HasMaxLength(253).IsRequired();
            node.Property(entity => entity.MqttPort).HasDefaultValue(1883);
            node.Property(entity => entity.TenantId).HasMaxLength(128).IsRequired();
        });

        modelBuilder.Entity<DeviceDefinition>(device =>
        {
            device.ToTable("Devices");
            device.HasKey(entity => entity.Id);
            device.Property(entity => entity.ActivationKey).HasMaxLength(512).IsRequired();
            device.Property(entity => entity.MqttPassword).HasMaxLength(512).IsRequired();
            device.Property(entity => entity.Name).HasMaxLength(80).IsRequired();
            device.Property(entity => entity.CloudDeviceId).HasMaxLength(128);
            device.Property(entity => entity.CollectionName).HasMaxLength(80).IsRequired();
            device.Property(entity => entity.OrderNumber).HasMaxLength(40);
            device.Property(entity => entity.FirmwareVersion).HasMaxLength(40);

            device.HasOne<ServerNodeDefinition>()
                .WithMany()
                .HasForeignKey(entity => entity.NodeId)
                .OnDelete(DeleteBehavior.Cascade);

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
    }
}
