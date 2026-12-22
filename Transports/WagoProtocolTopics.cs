namespace WagoCloudDeviceSimulator.Transports;

public static class WagoProtocolTopics
{
    public static string Handshake(string clientId, string messageType) =>
        $"{clientId}/{messageType}";

    public static string Data(string clientId, string protocolVersion, string messageType)
    {
        var prefix = protocolVersion == "1.0"
            ? string.Empty
            : $"{VersionPrefix(protocolVersion)}/";
        return $"{prefix}{clientId}/{messageType}";
    }

    private static string VersionPrefix(string protocolVersion)
    {
        var parts = protocolVersion.Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : protocolVersion;
    }
}
