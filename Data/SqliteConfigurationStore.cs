using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Data;

public sealed class SqliteConfigurationStore : ISimulatorConfigurationStore
{
    private readonly IDbContextFactory<SimulatorDbContext> _contextFactory;
    private readonly string _legacyJsonPath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly JsonSerializerOptions _legacyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public SqliteConfigurationStore(
        IDbContextFactory<SimulatorDbContext> contextFactory,
        IHostEnvironment environment)
    {
        _contextFactory = contextFactory;
        _legacyJsonPath = Path.Combine(environment.ContentRootPath, "App_Data", "devices.json");
    }

    public async Task<IReadOnlyList<DeviceDefinition>> LoadDevicesAsync(CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await context.Database.MigrateAsync(cancellationToken);

        var devices = await context.Devices
            .Include(device => device.Tags)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (devices.Count > 0)
            return devices;

        var legacyDevices = await ReadLegacyDevicesAsync(cancellationToken);
        if (legacyDevices.Count > 0)
        {
            await SaveDevicesAsync(legacyDevices, cancellationToken);
            return legacyDevices;
        }

        return Array.Empty<DeviceDefinition>();
    }

    public async Task SaveDevicesAsync(
        IReadOnlyCollection<DeviceDefinition> devices,
        CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
            await context.Database.MigrateAsync(cancellationToken);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await context.Devices.ExecuteDeleteAsync(cancellationToken);
            context.Devices.AddRange(devices.Select(device => device.Clone()));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<SubscriptionSettings> LoadSubscriptionAsync(CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await context.Database.MigrateAsync(cancellationToken);

        var subscription = await context.Subscriptions.FindAsync([1], cancellationToken);
        if (subscription is not null)
            return subscription;

        var legacyDevices = await ReadLegacyDevicesAsync(cancellationToken);
        subscription = new SubscriptionSettings
        {
            Hostname = legacyDevices.FirstOrDefault(device => !string.IsNullOrWhiteSpace(device.Hostname))?.Hostname
                ?? SubscriptionSettings.CreateDefault().Hostname
        };

        context.Subscriptions.Add(subscription);
        await context.SaveChangesAsync(cancellationToken);
        return subscription;
    }

    public async Task SaveSubscriptionAsync(
        SubscriptionSettings subscription,
        CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
            await context.Database.MigrateAsync(cancellationToken);

            var existing = await context.Subscriptions.FindAsync([1], cancellationToken);
            if (existing is null)
            {
                context.Subscriptions.Add(new SubscriptionSettings
                {
                    Id = 1,
                    Hostname = subscription.Hostname
                });
            }
            else
            {
                existing.Hostname = subscription.Hostname;
            }

            await context.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<IReadOnlyList<DeviceDefinition>> ReadLegacyDevicesAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_legacyJsonPath))
            return Array.Empty<DeviceDefinition>();

        await using var stream = File.OpenRead(_legacyJsonPath);
        var devices = await JsonSerializer.DeserializeAsync<List<DeviceDefinition>>(
            stream,
            _legacyJsonOptions,
            cancellationToken);
        return devices ?? new List<DeviceDefinition>();
    }
}
