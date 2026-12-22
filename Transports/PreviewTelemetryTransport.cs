using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public sealed class PreviewTelemetryTransport : ITelemetryTransport
{
    public Task ConnectAsync(DeviceDefinition device, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task PublishAsync(
        DeviceDefinition device,
        TelemetrySample sample,
        CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
