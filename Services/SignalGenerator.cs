using WagoCloudDeviceSimulator.Models;

namespace WagoCloudDeviceSimulator.Services;

public sealed class SignalGenerator
{
    private readonly DateTimeOffset _startedAt;
    private readonly Dictionary<string, double> _randomWalkValues = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _counterValues = new(StringComparer.OrdinalIgnoreCase);

    public SignalGenerator(DateTimeOffset? startedAt = null)
    {
        _startedAt = startedAt ?? DateTimeOffset.UtcNow;
    }

    public TelemetrySample Next(DeviceDefinition device, DateTimeOffset timestamp)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var elapsed = Math.Max(0, (timestamp - _startedAt).TotalSeconds);

        foreach (var tag in device.Tags)
        {
            values[tag.Name] = NextValue(tag, elapsed);
        }

        return new TelemetrySample(timestamp, values);
    }

    private object? NextValue(TagDefinition tag, double elapsed)
    {
        if (tag.ValueType == TagValueType.String)
        {
            return tag.TextValue;
        }

        if (tag.ValueType == TagValueType.Bool)
        {
            return tag.Signal == SignalKind.Toggle
                ? (long)(elapsed / tag.PeriodSeconds) % 2 == 1
                : tag.ConstantValue >= 1;
        }

        var value = tag.Signal switch
        {
            SignalKind.Sine => Sine(tag, elapsed),
            SignalKind.RandomWalk => RandomWalk(tag),
            SignalKind.Counter => Counter(tag),
            SignalKind.Constant => tag.ConstantValue,
            SignalKind.Toggle => (long)(elapsed / tag.PeriodSeconds) % 2 == 1
                ? tag.Maximum
                : tag.Minimum,
            _ => throw new ArgumentOutOfRangeException(nameof(tag), tag.Signal, "Unknown signal")
        };

        if (tag.ValueType == TagValueType.Dword)
            return Convert.ToInt64(Math.Round(value));

        return Math.Round(value, 3);
    }

    private static double Sine(TagDefinition tag, double elapsed)
    {
        var midpoint = (tag.Minimum + tag.Maximum) / 2;
        var amplitude = (tag.Maximum - tag.Minimum) / 2;
        return midpoint + amplitude * Math.Sin(2 * Math.PI * elapsed / tag.PeriodSeconds);
    }

    private double RandomWalk(TagDefinition tag)
    {
        if (!_randomWalkValues.TryGetValue(tag.Name, out var current))
        {
            current = (tag.Minimum + tag.Maximum) / 2;
        }

        var step = (tag.Maximum - tag.Minimum) * 0.04;
        current += (Random.Shared.NextDouble() * 2 - 1) * step;
        current = Math.Clamp(current, tag.Minimum, tag.Maximum);
        _randomWalkValues[tag.Name] = current;
        return current;
    }

    private long Counter(TagDefinition tag)
    {
        var minimum = Convert.ToInt64(tag.Minimum);
        var maximum = Convert.ToInt64(tag.Maximum);

        if (!_counterValues.TryGetValue(tag.Name, out var current))
        {
            current = minimum;
        }
        else
        {
            current = current >= maximum ? minimum : current + 1;
        }

        _counterValues[tag.Name] = current;
        return current;
    }
}
