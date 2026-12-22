using System.Collections.Concurrent;
using WagoCloudDeviceSimulator.Contracts;
using WagoCloudDeviceSimulator.Models;
using WagoCloudDeviceSimulator.Transports;

namespace WagoCloudDeviceSimulator.Services;

public sealed class DeviceRuntime
{
    private readonly TelemetryTransportFactory _transportFactory;
    private readonly SignalGenerator _signalGenerator = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly ConcurrentQueue<TelemetrySample> _samples = new();
    private CancellationTokenSource? _runCancellation;
    private Task? _runTask;
    private DeviceStatus _status = DeviceStatus.Stopped;
    private string? _lastError;
    private DateTimeOffset? _lastTelemetryAt;
    private long _messagesSent;
    private IReadOnlyDictionary<string, object?> _latestValues =
        new Dictionary<string, object?>();

    public DeviceRuntime(DeviceDefinition definition, TelemetryTransportFactory transportFactory)
    {
        Definition = definition;
        _transportFactory = transportFactory;
    }

    public DeviceDefinition Definition { get; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            if (_runTask is { IsCompleted: false })
                return;

            _runCancellation = new CancellationTokenSource();
            _lastError = null;
            _status = DeviceStatus.Connecting;
            _runTask = Task.Run(() => RunAsync(_runCancellation.Token), CancellationToken.None);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? runTask;

        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            runTask = _runTask;
            _runCancellation?.Cancel();
        }
        finally
        {
            _lifecycleGate.Release();
        }

        if (runTask is not null)
            await runTask.WaitAsync(cancellationToken);

        _status = DeviceStatus.Stopped;
    }

    public DeviceDto Snapshot() => new()
    {
        Id = Definition.Id,
        Name = Definition.Name,
        Transport = Definition.Transport,
        Hostname = Definition.Hostname,
        CloudDeviceId = Definition.CloudDeviceId,
        HasActivationKey = !string.IsNullOrWhiteSpace(Definition.ActivationKey),
        MqttPort = Definition.MqttPort,
        MqttUsername = Definition.MqttUsername,
        MqttUseTls = Definition.MqttUseTls,
        HasMqttPassword = !string.IsNullOrWhiteSpace(Definition.MqttPassword),
        TelemetryIntervalMs = Definition.TelemetryIntervalMs,
        CollectionId = Definition.CollectionId,
        CollectionName = Definition.CollectionName,
        OrderNumber = Definition.OrderNumber,
        FirmwareVersion = Definition.FirmwareVersion,
        Tags = Definition.Tags.Select(tag => tag.Clone()).ToArray(),
        Status = _status,
        LastError = _lastError,
        LastTelemetryAt = _lastTelemetryAt,
        MessagesSent = Interlocked.Read(ref _messagesSent),
        LatestValues = new Dictionary<string, object?>(_latestValues)
    };

    public IReadOnlyList<TelemetrySample> GetHistory(int take)
    {
        var history = _samples.ToArray();
        Array.Reverse(history);
        return history.Take(Math.Clamp(take, 1, 100)).ToArray();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var retryAttempt = 0;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    _status = DeviceStatus.Connecting;
                    await using var transport = _transportFactory.Create(Definition);
                    await transport.ConnectAsync(Definition, cancellationToken);
                    _status = DeviceStatus.Running;
                    _lastError = null;
                    retryAttempt = 0;

                    while (!cancellationToken.IsCancellationRequested)
                    {
                        var sample = _signalGenerator.Next(Definition, DateTimeOffset.UtcNow);
                        await transport.PublishAsync(Definition, sample, cancellationToken);
                        Record(sample);
                        await Task.Delay(Definition.TelemetryIntervalMs, cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    retryAttempt++;
                    _status = DeviceStatus.Faulted;
                    _lastError = $"{exception.Message} Retry {retryAttempt} is scheduled.";

                    var delaySeconds = Math.Min(30, Math.Pow(2, Math.Min(retryAttempt, 5)));
                    await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal stop requested through the API or application shutdown.
        }
        finally
        {
            _status = DeviceStatus.Stopped;
        }
    }

    private void Record(TelemetrySample sample)
    {
        _lastTelemetryAt = sample.Timestamp;
        _latestValues = sample.Values;
        Interlocked.Increment(ref _messagesSent);
        _samples.Enqueue(sample);

        while (_samples.Count > 100 && _samples.TryDequeue(out _))
        {
        }
    }
}
