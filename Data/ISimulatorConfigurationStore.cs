using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Data;

public interface ISimulatorConfigurationStore
{
    Task<IReadOnlyList<DeviceDefinition>> LoadDevicesAsync(CancellationToken cancellationToken);
    Task SaveDevicesAsync(IReadOnlyCollection<DeviceDefinition> devices, CancellationToken cancellationToken);
}
