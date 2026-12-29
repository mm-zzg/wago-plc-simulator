using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Data;

public sealed record SimulatorConfiguration(
    IReadOnlyList<ServerNodeDefinition> Nodes,
    IReadOnlyList<DeviceDefinition> Devices)
{
    public static SimulatorConfiguration Empty { get; } = new([], []);
}

public interface ISimulatorConfigurationStore
{
    Task<SimulatorConfiguration> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(
        IReadOnlyCollection<ServerNodeDefinition> nodes,
        IReadOnlyCollection<DeviceDefinition> devices,
        CancellationToken cancellationToken);
}
