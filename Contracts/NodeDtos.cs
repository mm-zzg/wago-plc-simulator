using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Contracts;

public sealed class UpsertServerNodeRequest
{
    public DeviceTransport Transport { get; set; } = DeviceTransport.WagoCloud;
    public string Hostname { get; set; } = "wagocloud.azure-devices.net";
    public int MqttPort { get; set; } = 1883;
    public bool MqttUseTls { get; set; }
    public string TenantId { get; set; } = string.Empty;
}

public sealed class ServerNodeDto
{
    public required Guid Id { get; init; }
    public required DeviceTransport Transport { get; init; }
    public required string Hostname { get; init; }
    public required int MqttPort { get; init; }
    public required bool MqttUseTls { get; init; }
    public required string TenantId { get; init; }
}
