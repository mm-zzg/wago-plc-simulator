using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Services;

public static partial class DeviceValidator
{
    public static void Validate(
        DeviceDefinition device,
        ServerNodeDefinition node,
        bool requireCredentials = false,
        bool loadingStoredDevice = false)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(device.Name) || device.Name.Length > 80)
            errors.Add("Device name is required and must not exceed 80 characters.");

        if (device.TelemetryIntervalMs is < 500 or > 300000)
            errors.Add("Telemetry interval must be between 500 and 300000 milliseconds.");

        if (!Enum.IsDefined(node.Transport))
            errors.Add("Select a supported server node transport type.");

        if (device.CollectionId is < 0 or > 255)
            errors.Add("Collection ID must be between 0 and 255.");

        if (string.IsNullOrWhiteSpace(device.CollectionName) ||
            !CollectionNameRegex().IsMatch(device.CollectionName))
            errors.Add("Collection name must not contain /, \\, # or ?.");

        if (node.Transport == DeviceTransport.WagoCloud)
        {
            if (string.IsNullOrWhiteSpace(device.CloudDeviceId))
                errors.Add("Cloud device ID is required for WAGO Cloud devices.");

            if (requireCredentials && string.IsNullOrWhiteSpace(device.ActivationKey))
                errors.Add("Activation key is required to start a WAGO Cloud device.");
        }

        if (node.Transport.IsMqttBroker())
        {
            if (!loadingStoredDevice && device.Name?.IndexOfAny(['/', '+', '#', '\0']) >= 0)
                errors.Add("WAGO PLC device names cannot contain /, +, # or a null character.");

            if (node.Transport == DeviceTransport.WagoPlcSaas && string.IsNullOrWhiteSpace(node.TenantId))
                errors.Add("Tenant ID is required for WAGO PLC (SaaS) nodes.");

            if (requireCredentials && string.IsNullOrWhiteSpace(device.MqttPassword))
                errors.Add(node.Transport == DeviceTransport.WagoPlcSaas
                    ? "An MQTT password is required for WAGO PLC (SaaS) devices."
                    : "An MQTT password is required for WAGO PLC devices.");

            if (device.MqttPassword.Length > 512)
                errors.Add("MQTT password cannot exceed 512 characters.");
        }

        if (device.Tags.Count is < 1 or > 50)
            errors.Add("Configure between 1 and 50 tags per device.");

        var duplicateTag = device.Tags
            .GroupBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateTag is not null)
            errors.Add($"Tag name '{duplicateTag.Key}' is duplicated.");

        foreach (var tag in device.Tags)
        {
            if (!TagNameRegex().IsMatch(tag.Name))
                errors.Add($"Tag '{tag.Name}' is invalid. Use letters, digits and underscores, starting with a letter or underscore.");

            if (tag.Unit.Length > 24)
                errors.Add($"Unit for tag '{tag.Name}' must not exceed 24 characters.");

            if (double.IsNaN(tag.Minimum) || double.IsInfinity(tag.Minimum) ||
                double.IsNaN(tag.Maximum) || double.IsInfinity(tag.Maximum) ||
                tag.Minimum >= tag.Maximum)
                errors.Add($"Tag '{tag.Name}' requires a finite minimum smaller than its maximum.");

            if (tag.PeriodSeconds is < 0.1 or > 86400)
                errors.Add($"Tag '{tag.Name}' requires a period between 0.1 and 86400 seconds.");

            if (tag.ValueType == TagValueType.String && tag.Signal != SignalKind.Constant)
                errors.Add($"String tag '{tag.Name}' only supports the constant signal.");

            if (tag.ValueType == TagValueType.Bool && tag.Signal is not (SignalKind.Constant or SignalKind.Toggle))
                errors.Add($"Boolean tag '{tag.Name}' only supports constant or toggle signals.");

            if (tag.ValueType == TagValueType.Dword &&
                (tag.Minimum < 0 || tag.Maximum > uint.MaxValue))
                errors.Add($"DWORD tag '{tag.Name}' must stay within the range 0 to {uint.MaxValue}.");
        }

        if (errors.Count > 0)
            throw new ValidationException(string.Join(" ", errors));
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex TagNameRegex();

    [GeneratedRegex(@"^[^/\\#?]{1,80}$", RegexOptions.CultureInvariant)]
    private static partial Regex CollectionNameRegex();
}
