namespace WagoCloudDeviceSimulator.Models;

public sealed record TelemetrySample(
    DateTimeOffset Timestamp,
    IReadOnlyDictionary<string, object?> Values);
