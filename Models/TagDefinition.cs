namespace WagoCloudDeviceSimulator.Models;

public sealed class TagDefinition
{
    public string Name { get; set; } = "Temperature";
    public string Unit { get; set; } = "°C";
    public TagValueType ValueType { get; set; } = TagValueType.Real;
    public SignalKind Signal { get; set; } = SignalKind.Sine;
    public double Minimum { get; set; }
    public double Maximum { get; set; } = 100;
    public double PeriodSeconds { get; set; } = 60;
    public double ConstantValue { get; set; }
    public string TextValue { get; set; } = string.Empty;

    public TagDefinition Clone() => (TagDefinition)MemberwiseClone();

    public static List<TagDefinition> CreateDefaults() =>
    [
        new TagDefinition
        {
            Name = "Temperature",
            Unit = "°C",
            ValueType = TagValueType.Real,
            Signal = SignalKind.Sine,
            Minimum = 15,
            Maximum = 35,
            PeriodSeconds = 60
        },
        new TagDefinition
        {
            Name = "Pressure",
            Unit = "bar",
            ValueType = TagValueType.Real,
            Signal = SignalKind.RandomWalk,
            Minimum = 1,
            Maximum = 5
        },
        new TagDefinition
        {
            Name = "CycleCount",
            Unit = "cycles",
            ValueType = TagValueType.Dword,
            Signal = SignalKind.Counter,
            Minimum = 0,
            Maximum = 100000
        },
        new TagDefinition
        {
            Name = "Running",
            Unit = string.Empty,
            ValueType = TagValueType.Bool,
            Signal = SignalKind.Toggle,
            Maximum = 1,
            ConstantValue = 1,
            PeriodSeconds = 30
        }
    ];
}
