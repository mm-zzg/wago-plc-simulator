using System.Buffers;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Transports;

public sealed class WagoPlcTelemetryTransport : ITelemetryTransport
{
    private readonly TaskCompletionSource<string> _cloudHello =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IMqttClient? _client;
    private string _deviceName = string.Empty;
    private string? _cloudHelloTopic;
    private string? _protocolVersion;

    public async Task ConnectAsync(
        DeviceDefinition device,
        ServerNodeDefinition node,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(device.MqttPassword))
            throw new InvalidOperationException("MQTT password is missing. Edit the device and enter its MQTT password.");
        if (node.Transport == DeviceTransport.WagoPlcSaas && string.IsNullOrWhiteSpace(node.TenantId))
            throw new InvalidOperationException("Tenant ID is missing. Edit the server node and enter its tenant ID.");

        var username = BuildMqttUsername(device, node);
        _deviceName = device.Name.Trim();
        _cloudHelloTopic = WagoProtocolTopics.Handshake(_deviceName, "CloudHello");
        _client = new MqttClientFactory().CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += OnApplicationMessageReceivedAsync;

        var optionsBuilder = new MqttClientOptionsBuilder()
            .WithTcpServer(node.Hostname, node.MqttPort)
            .WithClientId(Guid.NewGuid().ToString())
            .WithCredentials(username, device.MqttPassword)
            .WithCleanSession()
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30));

        if (node.MqttUseTls)
            optionsBuilder.WithTlsOptions(new MqttClientTlsOptions { UseTls = true });

        using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            connectTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            await _client.ConnectAsync(optionsBuilder.Build(), connectTimeout.Token);
        }

        await _client.SubscribeAsync(
            new MqttTopicFilterBuilder()
                .WithTopic(_cloudHelloTopic)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build(),
            cancellationToken);

        await PublishCoreAsync(
            WagoProtocolTopics.Handshake(_deviceName, "DeviceHello"),
            WagoProtocolMessages.DeviceHello(),
            cancellationToken);

        _protocolVersion = await _cloudHello.Task.WaitAsync(
            TimeSpan.FromSeconds(20),
            cancellationToken);

        if (!WagoProtocolMessages.SupportedVersions.Contains(_protocolVersion))
            throw new InvalidOperationException(
                $"The broker selected unsupported WAGO Protocol version '{_protocolVersion}'.");

        await PublishCoreAsync(
            WagoProtocolTopics.Data(_deviceName, _protocolVersion, "DeviceInfo"),
            WagoProtocolMessages.DeviceInfo(device, _protocolVersion),
            cancellationToken);
        await PublishCoreAsync(
            WagoProtocolTopics.Data(_deviceName, _protocolVersion, "DeviceState"),
            WagoProtocolMessages.DeviceState(DateTimeOffset.UtcNow, _protocolVersion),
            cancellationToken);
        await PublishCoreAsync(
            WagoProtocolTopics.Data(_deviceName, _protocolVersion, "TagConfiguration"),
            WagoProtocolMessages.TagConfiguration(device, _protocolVersion),
            cancellationToken);
    }

    public static string BuildMqttUsername(DeviceDefinition device, ServerNodeDefinition node) =>
        node.Transport == DeviceTransport.WagoPlcSaas
            ? $"{node.TenantId.Trim()}/{device.Name.Trim()}"
            : device.Name.Trim();

    public async Task PublishAsync(
        DeviceDefinition device,
        TelemetrySample sample,
        CancellationToken cancellationToken)
    {
        if (_client is null || _protocolVersion is null)
            throw new InvalidOperationException("The MQTT transport is not connected.");

        await PublishCoreAsync(
            WagoProtocolTopics.Data(_deviceName, _protocolVersion, "TagValues"),
            WagoProtocolMessages.TagValues(device, sample, _protocolVersion),
            cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is null)
            return;

        try
        {
            if (_client.IsConnected)
                await _client.DisconnectAsync(cancellationToken: CancellationToken.None);
        }
        catch
        {
            // Best-effort disconnect during shutdown or a failed connection attempt.
        }
        finally
        {
            _client.Dispose();
            _client = null;
        }
    }

    private Task OnApplicationMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        if (args.ApplicationMessage.Topic == _cloudHelloTopic)
        {
            try
            {
                var hello = JsonSerializer.Deserialize<CloudHelloMessage>(
                    args.ApplicationMessage.Payload.ToArray());
                if (!string.IsNullOrWhiteSpace(hello?.ProtocolVersion))
                    _cloudHello.TrySetResult(hello.ProtocolVersion);
            }
            catch (JsonException)
            {
                // Ignore unrelated or malformed messages and let the handshake timeout report failure.
            }
        }

        return Task.CompletedTask;
    }

    private Task PublishCoreAsync(string topic, object message, CancellationToken cancellationToken)
    {
        if (_client is null)
            throw new InvalidOperationException("The MQTT transport is not connected.");

        var payload = JsonSerializer.SerializeToNode(message)!.AsObject();
        payload["ClientId"] = _deviceName;
        var mqttMessage = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(WagoProtocolMessages.Serialize(payload))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();
        return _client.PublishAsync(mqttMessage, cancellationToken);
    }

    private sealed record CloudHelloMessage(string ProtocolVersion);
}
