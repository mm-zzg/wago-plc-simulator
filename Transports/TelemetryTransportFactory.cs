using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public class TelemetryTransportFactory
{
    public virtual ITelemetryTransport Create(DeviceDefinition device) => device.Transport switch
    {
        DeviceTransport.WagoCloud => new WagoCloudTelemetryTransport(),
        DeviceTransport.WagoPlc => new WagoPlcTelemetryTransport(),
        _ => throw new ArgumentOutOfRangeException(nameof(device), device.Transport, "Unknown transport")
    };
}
