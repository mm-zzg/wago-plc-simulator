namespace WagoCloudDeviceSimulator.Models;

public sealed class ServerNodeDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DeviceTransport Transport { get; set; } = DeviceTransport.WagoCloud;
    public string Hostname { get; set; } = "wagocloud.azure-devices.net";
    public int MqttPort { get; set; } = 1883;
    public bool MqttUseTls { get; set; }
    public string TenantId { get; set; } = string.Empty;

    public bool MatchesEndpoint(
        DeviceTransport transport,
        string hostname,
        int mqttPort,
        bool mqttUseTls,
        string tenantId = "")
    {
        if (Transport != transport || !string.Equals(Hostname, hostname, StringComparison.OrdinalIgnoreCase))
            return false;

        if (Transport == DeviceTransport.WagoCloud)
            return true;

        return MqttPort == mqttPort &&
               MqttUseTls == mqttUseTls &&
               (Transport != DeviceTransport.WagoPlcSaas ||
                string.Equals(TenantId, tenantId, StringComparison.OrdinalIgnoreCase));
    }

    public ServerNodeDefinition Clone() => new()
    {
        Id = Id,
        Transport = Transport,
        Hostname = Hostname,
        MqttPort = MqttPort,
        MqttUseTls = MqttUseTls,
        TenantId = TenantId
    };
}
