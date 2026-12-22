namespace WagoCloudDeviceSimulator.Models;

public enum DeviceTransport
{
    Preview,
    WagoCloud,
    WagoPlc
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
