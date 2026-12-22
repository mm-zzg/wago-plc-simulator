using System.Text.Json;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public static class WagoProtocolMessages
{
    public static readonly string[] SupportedVersions = ["1.0", "1.2", "1.4.0", "1.5.0"];

    public static object DeviceHello() => new
    {
        ProtocolVersions = SupportedVersions
    };

    public static object DeviceInfo(DeviceDefinition device, string protocolVersion) => new
    {
        MessageType = "DeviceInfo",
        WagoProtocol = protocolVersion,
        CurrentRuntimeVersion = "Simulation/1.0",
        DataAgentVersion = "WagoCloudDeviceSimulator/1.0",
        device.FirmwareVersion,
        HardwareReleaseIndex = "00",
        NTP = "system",
        LicenseInfo = string.Empty,
        device.OrderNumber,
        ProductDescription = device.Name,
        WebserverDefault = string.Empty,
        WebserverStateCodesys = string.Empty,
        WebserverStateECockpit = string.Empty,
        NetworkInterfaces = Array.Empty<object>(),
        IoModules = Array.Empty<object>(),
        ConfiguredFeatures = new[] { "DeviceStatusOnChange" }
    };

    public static object DeviceState(DateTimeOffset timestamp, string protocolVersion) => new
    {
        MessageType = "DeviceState",
        WagoProtocol = protocolVersion,
        CurrentTime = timestamp.ToString("O"),
        UserSwitch = "State:Run",
        Leds = new[]
        {
            new { Name = "SYS", State = "On", Color = "Green" },
            new { Name = "RUN", State = "On", Color = "Green" }
        }
    };

    public static object TagConfiguration(DeviceDefinition device, string protocolVersion) => new
    {
        MessageType = "TagConfiguration",
        WagoProtocol = protocolVersion,
        Complete = true,
        Collections = new[]
        {
            new
            {
                Id = device.CollectionId,
                device.CollectionName,
                SamplingControl = "iec_only",
                SamplingIntervalType = "equal",
                SampleContent = "all",
                SampleRate = device.TelemetryIntervalMs,
                PublishInterval = device.TelemetryIntervalMs,
                TagData = device.Tags.Select(tag => new
                {
                    Tag = tag.Name,
                    tag.Unit,
                    TypeId = 0,
                    ValueType = tag.ValueType switch
                    {
                        TagValueType.Real => "real",
                        TagValueType.Dword => "dword",
                        TagValueType.Bool => "bool",
                        TagValueType.String => "string",
                        _ => throw new ArgumentOutOfRangeException(nameof(tag), tag.ValueType, "Unknown tag type")
                    }
                }).ToArray()
            }
        }
    };

    public static object TagValues(
        DeviceDefinition device,
        TelemetrySample sample,
        string protocolVersion) => new
    {
        MessageType = "TagValues",
        WagoProtocol = protocolVersion,
        device.CollectionId,
        TagData = new[]
        {
            new
            {
                Time = sample.Timestamp.ToString("O"),
                sample.Values
            }
        }
    };

    public static byte[] Serialize(object payload) => JsonSerializer.SerializeToUtf8Bytes(payload);
}
