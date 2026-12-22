using System.Text.Json.Serialization;

namespace WagoCloudDeviceSimulator.Models;

public sealed class DeviceDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Simulated device";
    public DeviceTransport Transport { get; set; } = DeviceTransport.Preview;
    public string Hostname { get; set; } = "wagocloud.azure-devices.net";
    public string CloudDeviceId { get; set; } = string.Empty;

    [JsonIgnore]
    public string ActivationKey { get; set; } = string.Empty;

    public int TelemetryIntervalMs { get; set; } = 5000;
    public int CollectionId { get; set; }
    public string CollectionName { get; set; } = "ProcessData";
    public string OrderNumber { get; set; } = "750-8202";
    public string FirmwareVersion { get; set; } = "04.06.10";
    public List<TagDefinition> Tags { get; set; } = [];

    public DeviceDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        Transport = Transport,
        Hostname = Hostname,
        CloudDeviceId = CloudDeviceId,
        ActivationKey = ActivationKey,
        TelemetryIntervalMs = TelemetryIntervalMs,
        CollectionId = CollectionId,
        CollectionName = CollectionName,
        OrderNumber = OrderNumber,
        FirmwareVersion = FirmwareVersion,
        Tags = Tags.Select(tag => tag.Clone()).ToList()
    };

    public static DeviceDefinition CreatePreview(string name) => new()
    {
        Name = name,
        Tags = TagDefinition.CreateDefaults()
    };
}
