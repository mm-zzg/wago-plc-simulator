using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Contracts;

public sealed class UpsertDeviceRequest
{
    public string Name { get; set; } = string.Empty;
    public DeviceTransport Transport { get; set; } = DeviceTransport.WagoCloud;
    public string Hostname { get; set; } = "wagocloud.azure-devices.net";
    public string CloudDeviceId { get; set; } = string.Empty;
    public string ActivationKey { get; set; } = string.Empty;
    public int MqttPort { get; set; } = 1883;
    public string MqttUsername { get; set; } = string.Empty;
    public string MqttPassword { get; set; } = string.Empty;
    public bool MqttUseTls { get; set; }
    public int TelemetryIntervalMs { get; set; } = 5000;
    public int CollectionId { get; set; }
    public string CollectionName { get; set; } = "ProcessData";
    public string OrderNumber { get; set; } = "750-8202";
    public string FirmwareVersion { get; set; } = "04.06.10";
    public List<TagDefinition> Tags { get; set; } = [];
}

public sealed class DeviceDto
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required DeviceTransport Transport { get; init; }
    public required string Hostname { get; init; }
    public required string CloudDeviceId { get; init; }
    public required bool HasActivationKey { get; init; }
    public required int MqttPort { get; init; }
    public required string MqttUsername { get; init; }
    public required bool MqttUseTls { get; init; }
    public required bool HasMqttPassword { get; init; }
    public required int TelemetryIntervalMs { get; init; }
    public required int CollectionId { get; init; }
    public required string CollectionName { get; init; }
    public required string OrderNumber { get; init; }
    public required string FirmwareVersion { get; init; }
    public required IReadOnlyList<TagDefinition> Tags { get; init; }
    public required DeviceStatus Status { get; init; }
    public required string? LastError { get; init; }
    public required DateTimeOffset? LastTelemetryAt { get; init; }
    public required long MessagesSent { get; init; }
    public required IReadOnlyDictionary<string, object?> LatestValues { get; init; }
}
