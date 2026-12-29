namespace WagoCloudDeviceSimulator.Models;

public enum DeviceTransport
{
    WagoCloud,
    WagoPlc,
    WagoPlcSaas
}

public static class DeviceTransportExtensions
{
    public static bool IsMqttBroker(this DeviceTransport transport) =>
        transport is DeviceTransport.WagoPlc or DeviceTransport.WagoPlcSaas;
}

public enum DeviceStatus
{
    Stopped,
    Connecting,
    Running,
    Faulted
}

public enum SignalKind
{
    Sine,
    RandomWalk,
    Counter,
    Constant,
    Toggle
}

public enum TagValueType
{
    Real,
    Dword,
    Bool,
    String
}
