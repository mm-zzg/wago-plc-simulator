using System.ComponentModel.DataAnnotations;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Services;

public static class ServerNodeValidator
{
    public static void Validate(ServerNodeDefinition node)
    {
        var errors = new List<string>();

        if (!Enum.IsDefined(node.Transport))
            errors.Add("Select a supported server node transport type.");

        if (string.IsNullOrWhiteSpace(node.Hostname) ||
            node.Hostname.Length > 253 ||
            Uri.CheckHostName(node.Hostname) == UriHostNameType.Unknown)
        {
            errors.Add(node.Transport.IsMqttBroker()
                ? "A valid MQTT broker hostname or IP address is required."
                : "A valid IoT Hub hostname is required for WAGO Cloud nodes.");
        }

        if (node.Transport.IsMqttBroker() && node.MqttPort is < 1 or > 65535)
            errors.Add("MQTT broker port must be between 1 and 65535.");

        if (node.Transport == DeviceTransport.WagoPlcSaas)
        {
            if (string.IsNullOrWhiteSpace(node.TenantId))
                errors.Add("Tenant ID is required for WAGO PLC (SaaS) nodes.");
            else if (node.TenantId.Length > 128)
                errors.Add("Tenant ID cannot exceed 128 characters.");
            else if (node.TenantId.IndexOfAny(['/', '\0']) >= 0)
                errors.Add("Tenant ID cannot contain / or a null character.");
        }

        if (errors.Count > 0)
            throw new ValidationException(string.Join(" ", errors));
    }
}
