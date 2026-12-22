namespace WagoCloudDeviceSimulator.Contracts;

public sealed class SubscriptionDto
{
    public required string Hostname { get; init; }
    public required bool HasActivationKey { get; init; }
}

public sealed class UpdateSubscriptionRequest
{
    public string Hostname { get; set; } = "wagocloud.azure-devices.net";
    public string? ActivationKey { get; set; }
}
