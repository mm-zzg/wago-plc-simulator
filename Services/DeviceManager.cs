using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using WagoCloudDeviceSimulator.Contracts;
using WagoCloudDeviceSimulator.Data;
using WagoCloudDeviceSimulator.Models;
using WagoCloudDeviceSimulator.Transports;

namespace WagoCloudDeviceSimulator.Services;

public sealed class DeviceManager
{
    private readonly ConcurrentDictionary<Guid, DeviceRuntime> _devices = new();
    private readonly ConcurrentDictionary<Guid, ServerNodeDefinition> _nodes = new();
    private readonly ISimulatorConfigurationStore _store;
    private readonly TelemetryTransportFactory _transportFactory;

    public DeviceManager(ISimulatorConfigurationStore store, TelemetryTransportFactory transportFactory)
    {
        _store = store;
        _transportFactory = transportFactory;
    }

    public IReadOnlyList<ServerNodeDto> GetNodes() => _nodes.Values
        .Select(Snapshot)
        .OrderBy(node => node.Transport)
        .ThenBy(node => node.Hostname, StringComparer.OrdinalIgnoreCase)
        .ThenBy(node => node.MqttPort)
        .ThenBy(node => node.MqttUseTls)
        .ToArray();

    public ServerNodeDto GetNode(Guid id) => Snapshot(GetRequiredNode(id));

    public IReadOnlyList<DeviceDto> GetAll() => _devices.Values
        .Select(runtime => runtime.Snapshot())
        .OrderBy(device => device.Name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public DeviceDto Get(Guid id) => GetRequired(id).Snapshot();

    public async Task<ServerNodeDto> CreateNodeAsync(
        UpsertServerNodeRequest request,
        CancellationToken cancellationToken)
    {
        var node = MapNode(request, Guid.NewGuid());
        ServerNodeValidator.Validate(node);
        ValidateUniqueNode(node);

        if (!_nodes.TryAdd(node.Id, node))
            throw new InvalidOperationException("Could not allocate a server node identifier.");

        await SaveAsync(cancellationToken);
        return Snapshot(node);
    }

    public async Task<ServerNodeDto> UpdateNodeAsync(
        Guid id,
        UpsertServerNodeRequest request,
        CancellationToken cancellationToken)
    {
        var current = GetRequiredNode(id);
        if (request.Transport != current.Transport)
            throw new ValidationException("Server node transport cannot be changed. Delete the node and create a new one instead.");

        var updated = MapNode(request, id);
        ServerNodeValidator.Validate(updated);
        ValidateUniqueNode(updated);

        var affected = _devices.Values
            .Where(runtime => runtime.Definition.NodeId == id)
            .ToArray();
        await Task.WhenAll(affected.Select(runtime => runtime.StopAsync(cancellationToken)));

        _nodes[id] = updated;
        foreach (var runtime in affected)
        {
            _devices[runtime.Definition.Id] =
                new DeviceRuntime(runtime.Definition, updated, _transportFactory);
        }

        await SaveAsync(cancellationToken);
        return Snapshot(updated);
    }

    public async Task<bool> DeleteNodeAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!_nodes.TryRemove(id, out _))
            return false;

        var affected = _devices.Values
            .Where(runtime => runtime.Definition.NodeId == id)
            .ToArray();
        foreach (var runtime in affected)
            _devices.TryRemove(runtime.Definition.Id, out _);

        await Task.WhenAll(affected.Select(runtime => runtime.StopAsync(cancellationToken)));
        await SaveAsync(cancellationToken);
        return true;
    }

    public async Task<DeviceDto> CreateAsync(
        UpsertDeviceRequest request,
        CancellationToken cancellationToken)
    {
        var node = GetNodeForDevice(request.NodeId);
        var definition = Map(request, Guid.NewGuid(), node.Transport);
        DeviceValidator.Validate(definition, node, requireCredentials: true);
        ValidateUnique(definition, node);

        var runtime = new DeviceRuntime(definition, node, _transportFactory);
        if (!_devices.TryAdd(definition.Id, runtime))
            throw new InvalidOperationException("Could not allocate a device identifier.");

        await SaveAsync(cancellationToken);
        return runtime.Snapshot();
    }

    public async Task<DeviceDto> UpdateAsync(
        Guid id,
        UpsertDeviceRequest request,
        CancellationToken cancellationToken)
    {
        var current = GetRequired(id);
        var node = GetNodeForDevice(request.NodeId);
        var definition = Map(request, id, node.Transport);
        if (node.Transport == DeviceTransport.WagoCloud && string.IsNullOrWhiteSpace(definition.ActivationKey))
            definition.ActivationKey = current.Definition.ActivationKey;
        if (node.Transport.IsMqttBroker() &&
            string.IsNullOrWhiteSpace(definition.MqttPassword))
            definition.MqttPassword = current.Definition.MqttPassword;
        DeviceValidator.Validate(definition, node, requireCredentials: true);
        ValidateUnique(definition, node);

        await current.StopAsync(cancellationToken);
        var replacement = new DeviceRuntime(definition, node, _transportFactory);
        _devices[id] = replacement;
        await SaveAsync(cancellationToken);
        return replacement.Snapshot();
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!_devices.TryRemove(id, out var runtime))
            return false;

        await runtime.StopAsync(cancellationToken);
        await SaveAsync(cancellationToken);
        return true;
    }

    public async Task<DeviceDto> StartAsync(Guid id, CancellationToken cancellationToken)
    {
        var runtime = GetRequired(id);
        DeviceValidator.Validate(runtime.Definition, runtime.Node, requireCredentials: true);
        await runtime.StartAsync(cancellationToken);
        return runtime.Snapshot();
    }

    public async Task<DeviceDto> StopAsync(Guid id, CancellationToken cancellationToken)
    {
        var runtime = GetRequired(id);
        await runtime.StopAsync(cancellationToken);
        return runtime.Snapshot();
    }

    public async Task<IReadOnlyList<DeviceDto>> StartAllAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_devices.Values.Select(runtime => runtime.StartAsync(cancellationToken)));
        return GetAll();
    }

    public async Task<IReadOnlyList<DeviceDto>> StopAllAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_devices.Values.Select(runtime => runtime.StopAsync(cancellationToken)));
        return GetAll();
    }

    public IReadOnlyList<TelemetrySample> GetTelemetry(Guid id, int take) =>
        GetRequired(id).GetHistory(take);

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var configuration = await _store.LoadAsync(cancellationToken);

        foreach (var node in configuration.Nodes)
        {
            ServerNodeValidator.Validate(node);
            _nodes[node.Id] = node;
        }

        foreach (var definition in configuration.Devices)
        {
            if (!_nodes.TryGetValue(definition.NodeId, out var node))
                throw new InvalidOperationException(
                    $"Device '{definition.Name}' references server node '{definition.NodeId}', which does not exist.");

            if (node.Transport.IsMqttBroker())
                definition.CloudDeviceId = string.Empty;
            DeviceValidator.Validate(definition, node, loadingStoredDevice: true);
            _devices[definition.Id] = new DeviceRuntime(definition, node, _transportFactory);
        }
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_devices.Values.Select(runtime => runtime.StopAsync(cancellationToken)));
    }

    private DeviceRuntime GetRequired(Guid id) =>
        _devices.TryGetValue(id, out var runtime)
            ? runtime
            : throw new KeyNotFoundException($"Device '{id}' does not exist.");

    private ServerNodeDefinition GetRequiredNode(Guid id) =>
        _nodes.TryGetValue(id, out var node)
            ? node
            : throw new KeyNotFoundException($"Server node '{id}' does not exist.");

    private ServerNodeDefinition GetNodeForDevice(Guid nodeId)
    {
        if (nodeId == Guid.Empty)
            throw new ValidationException("Select a server node for this device.");

        return _nodes.TryGetValue(nodeId, out var node)
            ? node
            : throw new ValidationException($"Server node '{nodeId}' does not exist.");
    }

    private void ValidateUniqueNode(ServerNodeDefinition candidate)
    {
        var duplicate = _nodes.Values.FirstOrDefault(node =>
            node.Id != candidate.Id &&
            node.MatchesEndpoint(
                candidate.Transport,
                candidate.Hostname,
                candidate.MqttPort,
                candidate.MqttUseTls,
                candidate.TenantId));

        if (duplicate is null)
            return;

        throw new ValidationException(candidate.Transport switch
        {
            DeviceTransport.WagoCloud =>
                $"An IoT Hub node for hostname '{candidate.Hostname}' already exists.",
            DeviceTransport.WagoPlcSaas =>
                $"A WAGO PLC (SaaS) node for tenant '{candidate.TenantId}' at '{candidate.Hostname}:{candidate.MqttPort}' with {(candidate.MqttUseTls ? "TLS" : "TCP")} already exists.",
            _ =>
                $"An MQTT broker node for '{candidate.Hostname}:{candidate.MqttPort}' with {(candidate.MqttUseTls ? "TLS" : "TCP")} already exists."
        });
    }

    private void ValidateUnique(DeviceDefinition candidate, ServerNodeDefinition node)
    {
        var others = _devices.Values
            .Select(runtime => runtime.Definition)
            .Where(device => device.Id != candidate.Id)
            .ToArray();

        if (others.Any(device => string.Equals(device.Name, candidate.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"A device named '{candidate.Name}' already exists.");

        if (node.Transport == DeviceTransport.WagoCloud && others.Any(device =>
                device.NodeId == node.Id &&
                string.Equals(device.CloudDeviceId, candidate.CloudDeviceId, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"Cloud device ID '{candidate.CloudDeviceId}' is already assigned on IoT Hub '{node.Hostname}'.");
    }

    private Task SaveAsync(CancellationToken cancellationToken) =>
        _store.SaveAsync(
            _nodes.Values.Select(node => node.Clone()).ToArray(),
            _devices.Values.Select(runtime => runtime.Definition).ToArray(),
            cancellationToken);

    private static ServerNodeDto Snapshot(ServerNodeDefinition node) => new()
    {
        Id = node.Id,
        Transport = node.Transport,
        Hostname = node.Hostname,
        MqttPort = node.MqttPort,
        MqttUseTls = node.MqttUseTls,
        TenantId = node.TenantId
    };

    private static ServerNodeDefinition MapNode(UpsertServerNodeRequest request, Guid id) => new()
    {
        Id = id,
        Transport = request.Transport,
        Hostname = request.Hostname.Trim(),
        MqttPort = request.Transport.IsMqttBroker() ? request.MqttPort : 1883,
        MqttUseTls = request.Transport.IsMqttBroker() && request.MqttUseTls,
        TenantId = request.Transport == DeviceTransport.WagoPlcSaas
            ? request.TenantId.Trim()
            : string.Empty
    };

    private static DeviceDefinition Map(
        UpsertDeviceRequest request,
        Guid id,
        DeviceTransport transport) => new()
    {
        Id = id,
        NodeId = request.NodeId,
        Name = request.Name.Trim(),
        CloudDeviceId = transport == DeviceTransport.WagoCloud ? request.CloudDeviceId.Trim() : string.Empty,
        ActivationKey = transport == DeviceTransport.WagoCloud
            ? request.ActivationKey.Trim()
            : string.Empty,
        MqttPassword = transport.IsMqttBroker()
            ? request.MqttPassword
            : string.Empty,
        TelemetryIntervalMs = request.TelemetryIntervalMs,
        CollectionId = request.CollectionId,
        CollectionName = request.CollectionName.Trim(),
        OrderNumber = request.OrderNumber.Trim(),
        FirmwareVersion = request.FirmwareVersion.Trim(),
        Tags = request.Tags.Select(tag => new TagDefinition
        {
            Name = tag.Name.Trim(),
            Unit = tag.Unit.Trim(),
            ValueType = tag.ValueType,
            Signal = tag.Signal,
            Minimum = tag.Minimum,
            Maximum = tag.Maximum,
            PeriodSeconds = tag.PeriodSeconds,
            ConstantValue = tag.ConstantValue,
            TextValue = tag.TextValue
        }).ToList()
    };
}

public sealed class DeviceManagerHostedService(DeviceManager manager) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        manager.InitializeAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) =>
        manager.ShutdownAsync(cancellationToken);
}
