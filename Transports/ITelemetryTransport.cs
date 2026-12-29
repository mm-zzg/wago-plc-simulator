using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public interface ITelemetryTransport : IAsyncDisposable
{
    Task ConnectAsync(
        DeviceDefinition device,
        ServerNodeDefinition node,
        CancellationToken cancellationToken);

    Task PublishAsync(
        DeviceDefinition device,
        TelemetrySample sample,
        CancellationToken cancellationToken);
}
