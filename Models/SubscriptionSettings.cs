namespace WagoCloudDeviceSimulator.Models;

public sealed class SubscriptionSettings
{
    public int Id { get; set; } = 1;
    public string Hostname { get; set; } = "wagocloud.azure-devices.net";

    public static SubscriptionSettings CreateDefault() => new();
}
