using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public sealed class TelemetryTransportFactory
{
    public ITelemetryTransport Create(DeviceDefinition device) => device.Transport switch
    {
        DeviceTransport.Preview => new PreviewTelemetryTransport(),
        DeviceTransport.WagoCloud => new WagoCloudTelemetryTransport(),
        DeviceTransport.WagoPlc => new WagoPlcTelemetryTransport(),
        _ => throw new ArgumentOutOfRangeException(nameof(device), device.Transport, "Unknown transport")
    };
}
