using System.Text.Json;
using Microsoft.Azure.Devices.Client;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public sealed class WagoCloudTelemetryTransport : ITelemetryTransport
{
    private readonly TaskCompletionSource<string> _cloudHello =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private DeviceClient? _client;
    private string? _protocolVersion;

    public async Task ConnectAsync(
        DeviceDefinition device,
        ServerNodeDefinition node,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(device.ActivationKey))
            throw new InvalidOperationException("Activation key is missing. Edit the device and enter its WAGO Cloud activation key.");

        var authentication = new DeviceAuthenticationWithRegistrySymmetricKey(
            device.CloudDeviceId,
            device.ActivationKey);

        _client = DeviceClient.Create(node.Hostname, authentication, TransportType.Mqtt);
        await _client.SetReceiveMessageHandlerAsync(ReceiveMessageAsync, null, cancellationToken);
        await _client.OpenAsync(cancellationToken);
        await SendAsync("DeviceHello", WagoProtocolMessages.DeviceHello(), cancellationToken);

        var timeout = Task.Delay(TimeSpan.FromSeconds(20), cancellationToken);
        var completed = await Task.WhenAny(_cloudHello.Task, timeout);
        if (completed != _cloudHello.Task)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("WAGO Cloud did not complete the protocol handshake within 20 seconds.");
        }

        _protocolVersion = await _cloudHello.Task;
        if (!WagoProtocolMessages.SupportedVersions.Contains(_protocolVersion, StringComparer.Ordinal))
            throw new NotSupportedException($"WAGO Cloud selected unsupported protocol version '{_protocolVersion}'.");

        await SendAsync(
            "DeviceInfo",
            WagoProtocolMessages.DeviceInfo(device, _protocolVersion),
            cancellationToken);
        await SendAsync(
            "DeviceState",
            WagoProtocolMessages.DeviceState(DateTimeOffset.UtcNow, _protocolVersion),
            cancellationToken);
        await SendAsync(
            "TagConfiguration",
            WagoProtocolMessages.TagConfiguration(device, _protocolVersion),
            cancellationToken);
    }

    public Task PublishAsync(
        DeviceDefinition device,
        TelemetrySample sample,
        CancellationToken cancellationToken)
    {
        if (_client is null || _protocolVersion is null)
            throw new InvalidOperationException("The WAGO Cloud transport is not connected.");

        return SendAsync(
            "TagValues",
            WagoProtocolMessages.TagValues(device, sample, _protocolVersion),
            cancellationToken);
    }

    private Task ReceiveMessageAsync(Message message, object? userContext)
    {
        try
        {
            if (message.Properties.TryGetValue("MessageType", out var messageType) &&
                messageType == "CloudHello")
            {
                var response = JsonSerializer.Deserialize<CloudHelloMessage>(message.GetBytes());
                if (!string.IsNullOrWhiteSpace(response?.ProtocolVersion))
                    _cloudHello.TrySetResult(response.ProtocolVersion);
            }
        }
        finally
        {
            message.Dispose();
        }

        return Task.CompletedTask;
    }

    private async Task SendAsync(string messageType, object payload, CancellationToken cancellationToken)
    {
        if (_client is null)
            throw new InvalidOperationException("The WAGO Cloud client has not been created.");

        using var message = new Message(WagoProtocolMessages.Serialize(payload))
        {
            ContentType = "application/json",
            ContentEncoding = "utf-8"
        };
        message.Properties.Add("MessageType", messageType);
        await _client.SendEventAsync(message, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is null)
            return;

        try
        {
            await _client.CloseAsync(CancellationToken.None);
        }
        catch
        {
            // The runtime is already stopping; disposal must remain best-effort.
        }
        finally
        {
            _client.Dispose();
            _client = null;
        }
    }

    private sealed record CloudHelloMessage(string ProtocolVersion);
}
