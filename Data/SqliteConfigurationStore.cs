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

    public async Task<SimulatorConfiguration> LoadAsync(CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await context.Database.MigrateAsync(cancellationToken);

        var nodes = await context.Nodes
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var devices = await context.Devices
            .Include(device => device.Tags)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (nodes.Count > 0 || devices.Count > 0)
            return new SimulatorConfiguration(nodes, devices);

        var legacy = await ReadLegacyConfigurationAsync(cancellationToken);
        if (legacy.Nodes.Count > 0)
        {
            await SaveAsync(legacy.Nodes, legacy.Devices, cancellationToken);
            return legacy;
        }

        return SimulatorConfiguration.Empty;
    }

    public async Task SaveAsync(
        IReadOnlyCollection<ServerNodeDefinition> nodes,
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
            await context.Nodes.ExecuteDeleteAsync(cancellationToken);

            context.Nodes.AddRange(nodes.Select(node => node.Clone()));
            await context.SaveChangesAsync(cancellationToken);

            context.Devices.AddRange(devices.Select(device => device.Clone()));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<SimulatorConfiguration> ReadLegacyConfigurationAsync(
        CancellationToken cancellationToken)
    {
        if (!File.Exists(_legacyJsonPath))
            return SimulatorConfiguration.Empty;

        await using var stream = File.OpenRead(_legacyJsonPath);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return SimulatorConfiguration.Empty;

        var nodes = new List<ServerNodeDefinition>();
        var devices = new List<DeviceDefinition>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.TryGetProperty("transport", out var transport) &&
                string.Equals(transport.GetString(), "preview", StringComparison.OrdinalIgnoreCase))
                continue;

            var legacy = element.Deserialize<LegacyDeviceDefinition>(_legacyJsonOptions);
            if (legacy is null)
                continue;

            var hostname = string.IsNullOrWhiteSpace(legacy.Hostname)
                ? "wagocloud.azure-devices.net"
                : legacy.Hostname.Trim();
            var port = legacy.Transport.IsMqttBroker() ? legacy.MqttPort : 1883;
            var useTls = legacy.Transport.IsMqttBroker() && legacy.MqttUseTls;
            var tenantId = legacy.Transport == DeviceTransport.WagoPlcSaas
                ? legacy.TenantId.Trim()
                : string.Empty;
            var node = nodes.FirstOrDefault(candidate =>
                candidate.MatchesEndpoint(legacy.Transport, hostname, port, useTls, tenantId));
            if (node is null)
            {
                node = new ServerNodeDefinition
                {
                    Transport = legacy.Transport,
                    Hostname = hostname,
                    MqttPort = port,
                    MqttUseTls = useTls,
                    TenantId = tenantId
                };
                nodes.Add(node);
            }

            devices.Add(new DeviceDefinition
            {
                Id = legacy.Id,
                NodeId = node.Id,
                Name = legacy.Name,
                CloudDeviceId = legacy.CloudDeviceId,
                ActivationKey = legacy.ActivationKey,
                MqttPassword = legacy.MqttPassword,
                TelemetryIntervalMs = legacy.TelemetryIntervalMs,
                CollectionId = legacy.CollectionId,
                CollectionName = legacy.CollectionName,
                OrderNumber = legacy.OrderNumber,
                FirmwareVersion = legacy.FirmwareVersion,
                Tags = legacy.Tags.Select(tag => tag.Clone()).ToList()
            });
        }

        return devices.Count > 0
            ? new SimulatorConfiguration(nodes, devices)
            : SimulatorConfiguration.Empty;
    }

    private sealed class LegacyDeviceDefinition
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = "Simulated device";
        public DeviceTransport Transport { get; set; } = DeviceTransport.WagoCloud;
        public string Hostname { get; set; } = "wagocloud.azure-devices.net";
        public string CloudDeviceId { get; set; } = string.Empty;
        public string TenantId { get; set; } = string.Empty;
        public string ActivationKey { get; set; } = string.Empty;
        public int MqttPort { get; set; } = 1883;
        public string MqttPassword { get; set; } = string.Empty;
        public bool MqttUseTls { get; set; }
        public int TelemetryIntervalMs { get; set; } = 5000;
        public int CollectionId { get; set; }
        public string CollectionName { get; set; } = "ProcessData";
        public string OrderNumber { get; set; } = "750-8202";
        public string FirmwareVersion { get; set; } = "04.06.10";
        public List<TagDefinition> Tags { get; set; } = [];
    }
}
