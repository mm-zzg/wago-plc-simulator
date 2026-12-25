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

    private async Task<IReadOnlyList<DeviceDefinition>> ReadLegacyDevicesAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_legacyJsonPath))
            return Array.Empty<DeviceDefinition>();

        await using var stream = File.OpenRead(_legacyJsonPath);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return Array.Empty<DeviceDefinition>();

        var devices = new List<DeviceDefinition>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.TryGetProperty("transport", out var transport) &&
                string.Equals(transport.GetString(), "preview", StringComparison.OrdinalIgnoreCase))
                continue;

            var device = element.Deserialize<DeviceDefinition>(_legacyJsonOptions);
            if (device is not null)
                devices.Add(device);
        }

        return devices;
    }
}
