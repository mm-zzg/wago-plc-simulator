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
    private readonly ISimulatorConfigurationStore _store;
    private readonly TelemetryTransportFactory _transportFactory;

    public DeviceManager(ISimulatorConfigurationStore store, TelemetryTransportFactory transportFactory)
    {
        _store = store;
        _transportFactory = transportFactory;
    }

    public IReadOnlyList<DeviceDto> GetAll() => _devices.Values
        .Select(runtime => runtime.Snapshot())
        .OrderBy(device => device.Name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public DeviceDto Get(Guid id) => GetRequired(id).Snapshot();

    public async Task<DeviceDto> CreateAsync(
        UpsertDeviceRequest request,
        CancellationToken cancellationToken)
    {
        var definition = Map(request, Guid.NewGuid());
        DeviceValidator.Validate(definition, requireActivationKey: true);
        ValidateUnique(definition);

        var runtime = new DeviceRuntime(definition, _transportFactory);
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
        var definition = Map(request, id);
        if (definition.Transport == DeviceTransport.WagoCloud && string.IsNullOrWhiteSpace(definition.ActivationKey))
            definition.ActivationKey = current.Definition.ActivationKey;
        if (definition.Transport == DeviceTransport.WagoPlc &&
            !string.IsNullOrWhiteSpace(definition.MqttUsername) &&
            string.IsNullOrEmpty(definition.MqttPassword))
            definition.MqttPassword = current.Definition.MqttPassword;
        DeviceValidator.Validate(definition, requireActivationKey: true);
        ValidateUnique(definition);

        await current.StopAsync(cancellationToken);
        var replacement = new DeviceRuntime(definition, _transportFactory);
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
        DeviceValidator.Validate(runtime.Definition, requireActivationKey: true);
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
        var definitions = await _store.LoadDevicesAsync(cancellationToken);
        if (definitions.Count == 0)
        {
            definitions =
            [
                DeviceDefinition.CreatePreview("Packaging Line A"),
                DeviceDefinition.CreatePreview("Energy Meter B"),
                DeviceDefinition.CreatePreview("HVAC Demo C")
            ];
        }

        foreach (var definition in definitions)
        {
            DeviceValidator.Validate(definition);
            _devices[definition.Id] = new DeviceRuntime(definition, _transportFactory);
        }

        await SaveAsync(cancellationToken);
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_devices.Values.Select(runtime => runtime.StopAsync(cancellationToken)));
    }

    private DeviceRuntime GetRequired(Guid id) =>
        _devices.TryGetValue(id, out var runtime)
            ? runtime
            : throw new KeyNotFoundException($"Device '{id}' does not exist.");

    private void ValidateUnique(DeviceDefinition candidate)
    {
        var others = _devices.Values
            .Select(runtime => runtime.Definition)
            .Where(device => device.Id != candidate.Id)
            .ToArray();

        if (others.Any(device => string.Equals(device.Name, candidate.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"A device named '{candidate.Name}' already exists.");

        if (candidate.Transport == DeviceTransport.WagoCloud && others.Any(device =>
                device.Transport == DeviceTransport.WagoCloud &&
                string.Equals(device.Hostname, candidate.Hostname, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(device.CloudDeviceId, candidate.CloudDeviceId, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"Cloud device ID '{candidate.CloudDeviceId}' is already assigned on hostname '{candidate.Hostname}'.");

        if (candidate.Transport == DeviceTransport.WagoPlc && others.Any(device =>
                device.Transport == DeviceTransport.WagoPlc &&
                device.MqttPort == candidate.MqttPort &&
                string.Equals(device.Hostname, candidate.Hostname, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(device.CloudDeviceId, candidate.CloudDeviceId, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"MQTT client ID '{candidate.CloudDeviceId}' is already assigned on broker '{candidate.Hostname}:{candidate.MqttPort}'.");
    }

    private Task SaveAsync(CancellationToken cancellationToken) =>
        _store.SaveDevicesAsync(
            _devices.Values.Select(runtime => runtime.Definition).ToArray(),
            cancellationToken);

    private static DeviceDefinition Map(UpsertDeviceRequest request, Guid id) => new()
    {
        Id = id,
        Name = request.Name.Trim(),
        Transport = request.Transport,
        Hostname = request.Hostname.Trim(),
        CloudDeviceId = request.CloudDeviceId.Trim(),
        ActivationKey = request.Transport == DeviceTransport.WagoCloud
            ? request.ActivationKey.Trim()
            : string.Empty,
        MqttPort = request.MqttPort,
        MqttUsername = request.MqttUsername.Trim(),
        MqttPassword = request.Transport == DeviceTransport.WagoPlc &&
                       !string.IsNullOrWhiteSpace(request.MqttUsername)
            ? request.MqttPassword
            : string.Empty,
        MqttUseTls = request.MqttUseTls,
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
