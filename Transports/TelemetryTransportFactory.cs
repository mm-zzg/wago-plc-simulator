using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public class TelemetryTransportFactory
{
    public virtual ITelemetryTransport Create(ServerNodeDefinition node) => node.Transport switch
    {
        DeviceTransport.WagoCloud => new WagoCloudTelemetryTransport(),
        DeviceTransport.WagoPlc or DeviceTransport.WagoPlcSaas => new WagoPlcTelemetryTransport(),
        _ => throw new ArgumentOutOfRangeException(nameof(node), node.Transport, "Unknown transport")
    };
}
