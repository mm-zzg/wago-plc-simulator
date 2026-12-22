using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public interface ITelemetryTransport : IAsyncDisposable
{
    Task ConnectAsync(DeviceDefinition device, CancellationToken cancellationToken);

    Task PublishAsync(
        DeviceDefinition device,
        TelemetrySample sample,
        CancellationToken cancellationToken);
}
