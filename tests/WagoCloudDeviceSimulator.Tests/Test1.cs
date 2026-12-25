using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using WagoCloudDeviceSimulator.Contracts;
using WagoCloudDeviceSimulator.Data;
using WagoCloudDeviceSimulator.Models;
using WagoCloudDeviceSimulator.Services;
using WagoCloudDeviceSimulator.Transports;

namespace WagoCloudDeviceSimulator.Tests;

[TestClass]
public sealed class SignalGeneratorTests
{
    private static readonly DateTimeOffset StartedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void Sine_starts_at_midpoint_and_reaches_maximum_after_quarter_period()
    {
        var generator = new SignalGenerator(StartedAt);
        var device = DeviceWith(new TagDefinition
        {
            Name = "Temperature",
            ValueType = TagValueType.Real,
            Signal = SignalKind.Sine,
            Minimum = 10,
            Maximum = 30,
            PeriodSeconds = 60
        });

        var initial = generator.Next(device, StartedAt);
        var quarterPeriod = generator.Next(device, StartedAt.AddSeconds(15));

        Assert.AreEqual(20d, initial.Values["Temperature"]);
        Assert.AreEqual(30d, quarterPeriod.Values["Temperature"]);
    }

    [TestMethod]
    public void Counter_wraps_to_minimum()
    {
        var generator = new SignalGenerator(StartedAt);
        var device = DeviceWith(new TagDefinition
        {
            Name = "Count",
            ValueType = TagValueType.Dword,
            Signal = SignalKind.Counter,
            Minimum = 1,
            Maximum = 2
        });

        Assert.AreEqual(1L, generator.Next(device, StartedAt).Values["Count"]);
        Assert.AreEqual(2L, generator.Next(device, StartedAt.AddSeconds(1)).Values["Count"]);
        Assert.AreEqual(1L, generator.Next(device, StartedAt.AddSeconds(2)).Values["Count"]);
    }

    [TestMethod]
    public void Random_walk_is_clamped_to_configured_range()
    {
        var generator = new SignalGenerator(StartedAt);
        var device = DeviceWith(new TagDefinition
        {
            Name = "Pressure",
            ValueType = TagValueType.Real,
            Signal = SignalKind.RandomWalk,
            Minimum = 1,
            Maximum = 2
        });

        for (var index = 0; index < 100; index++)
        {
            var value = Convert.ToDouble(generator.Next(device, StartedAt.AddSeconds(index)).Values["Pressure"]);
            Assert.IsGreaterThanOrEqualTo(1d, value);
            Assert.IsLessThanOrEqualTo(2d, value);
        }
    }

    [TestMethod]
    public void Toggle_alternates_boolean_value()
    {
        var generator = new SignalGenerator(StartedAt);
        var device = DeviceWith(new TagDefinition
        {
            Name = "Running",
            ValueType = TagValueType.Bool,
            Signal = SignalKind.Toggle,
            Minimum = 0,
            Maximum = 1,
            PeriodSeconds = 10
        });

        Assert.IsFalse((bool)generator.Next(device, StartedAt).Values["Running"]!);
        Assert.IsTrue((bool)generator.Next(device, StartedAt.AddSeconds(10)).Values["Running"]!);
        Assert.IsFalse((bool)generator.Next(device, StartedAt.AddSeconds(20)).Values["Running"]!);
    }

    private static DeviceDefinition DeviceWith(TagDefinition tag) => new() { Tags = [tag] };
}

[TestClass]
public sealed class WagoProtocolMessagesTests
{
    [TestMethod]
    public void Tag_configuration_declares_collection_and_typed_tags()
    {
        var device = DeviceDefinition.Create("Line A");

        var json = Serialize(WagoProtocolMessages.TagConfiguration(device, "1.5.0"));
        var collection = json.RootElement.GetProperty("Collections")[0];

        Assert.AreEqual("TagConfiguration", json.RootElement.GetProperty("MessageType").GetString());
        Assert.AreEqual("1.5.0", json.RootElement.GetProperty("WagoProtocol").GetString());
        Assert.AreEqual("ProcessData", collection.GetProperty("CollectionName").GetString());
        Assert.AreEqual("iec_only", collection.GetProperty("SamplingControl").GetString());
        Assert.AreEqual("real", collection.GetProperty("TagData")[0].GetProperty("ValueType").GetString());
        Assert.AreEqual("dword", collection.GetProperty("TagData")[2].GetProperty("ValueType").GetString());
    }

    [TestMethod]
    public void Tag_values_uses_wago_protocol_envelope()
    {
        var device = DeviceDefinition.Create("Line A");
        var sample = new TelemetrySample(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new Dictionary<string, object?> { ["Temperature"] = 22.5 });

        var json = Serialize(WagoProtocolMessages.TagValues(device, sample, "1.5.0"));
        var data = json.RootElement.GetProperty("TagData")[0];

        Assert.AreEqual("TagValues", json.RootElement.GetProperty("MessageType").GetString());
        Assert.AreEqual(0, json.RootElement.GetProperty("CollectionId").GetInt32());
        Assert.AreEqual(22.5, data.GetProperty("Values").GetProperty("Temperature").GetDouble());
        Assert.EndsWith("+00:00", data.GetProperty("Time").GetString());
    }

    private static JsonDocument Serialize(object message) =>
        JsonDocument.Parse(WagoProtocolMessages.Serialize(message));
}

[TestClass]
public sealed class WagoProtocolTopicsTests
{
    [TestMethod]
    public void Handshake_topics_use_unversioned_client_id()
    {
        Assert.AreEqual("plc-01/DeviceHello", WagoProtocolTopics.Handshake("plc-01", "DeviceHello"));
        Assert.AreEqual("plc-01/CloudHello", WagoProtocolTopics.Handshake("plc-01", "CloudHello"));
    }

    [TestMethod]
    [DataRow("1.0", "plc-01/TagValues")]
    [DataRow("1.2", "1.2/plc-01/TagValues")]
    [DataRow("1.4.0", "1.4/plc-01/TagValues")]
    [DataRow("1.5.0", "1.5/plc-01/TagValues")]
    public void Data_topics_use_the_negotiated_protocol_version(string version, string expected)
    {
        Assert.AreEqual(expected, WagoProtocolTopics.Data("plc-01", version, "TagValues"));
    }

    [TestMethod]
    public void Factory_selects_direct_mqtt_for_wago_plc()
    {
        var device = DeviceDefinition.Create("PLC");
        device.Transport = DeviceTransport.WagoPlc;

        Assert.IsInstanceOfType<WagoPlcTelemetryTransport>(new TelemetryTransportFactory().Create(device));
    }
}

[TestClass]
public sealed class DeviceValidatorTests
{
    [TestMethod]
    public void Cloud_device_requires_its_own_activation_key_when_starting()
    {
        var device = DeviceDefinition.Create("Cloud device");
        device.Transport = DeviceTransport.WagoCloud;
        device.CloudDeviceId = "cloud-device-1";

        Assert.ThrowsExactly<ValidationException>(() =>
            DeviceValidator.Validate(device, requireActivationKey: true));
    }

    [TestMethod]
    public void Wago_plc_requires_a_topic_safe_client_id_and_valid_port()
    {
        var device = DeviceDefinition.Create("PLC device");
        device.Transport = DeviceTransport.WagoPlc;
        device.Hostname = "mqtt.local";
        device.CloudDeviceId = "plc/invalid";
        device.MqttPort = 0;

        Assert.ThrowsExactly<ValidationException>(() => DeviceValidator.Validate(device));

        device.CloudDeviceId = "plc-01";
        device.MqttPort = 1883;
        DeviceValidator.Validate(device);
    }

    [TestMethod]
    public void Duplicate_tag_names_are_rejected_case_insensitively()
    {
        var device = DeviceDefinition.Create("Invalid device");
        device.Tags =
        [
            new TagDefinition { Name = "Temperature" },
            new TagDefinition { Name = "temperature" }
        ];

        Assert.ThrowsExactly<ValidationException>(() => DeviceValidator.Validate(device));
    }
}

[TestClass]
public sealed class DeviceManagerTests
{
    [TestMethod]
    public async Task Multiple_devices_generate_independent_telemetry()
    {
        var manager = new DeviceManager(new InMemoryConfigurationStore(), new FakeTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);

        var first = await manager.CreateAsync(Request("Test Line A", "test-device-a"), CancellationToken.None);
        var second = await manager.CreateAsync(Request("Test Line B", "test-device-b"), CancellationToken.None);
        await manager.StartAllAsync(CancellationToken.None);
        await Task.Delay(900);
        await manager.StopAllAsync(CancellationToken.None);

        Assert.IsGreaterThan(0L, manager.Get(first.Id).MessagesSent);
        Assert.IsGreaterThan(0L, manager.Get(second.Id).MessagesSent);
        Assert.AreEqual(DeviceStatus.Stopped, manager.Get(first.Id).Status);
        Assert.IsNotEmpty(manager.GetTelemetry(first.Id, 10));
    }

    [TestMethod]
    public async Task Activation_keys_are_per_device_and_blank_update_preserves_current_key()
    {
        var manager = new DeviceManager(new InMemoryConfigurationStore(), new TelemetryTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);

        var first = await manager.CreateAsync(
            Request("Cloud Line A", "shared-cloud-id", "first.azure-devices.net", "first-secret"),
            CancellationToken.None);
        var second = await manager.CreateAsync(
            Request("Cloud Line B", "shared-cloud-id", "second.azure-devices.net", "second-secret"),
            CancellationToken.None);

        var updatedFirst = await manager.UpdateAsync(
            first.Id,
            Request("Cloud Line A", "shared-cloud-id", "updated.azure-devices.net", string.Empty),
            CancellationToken.None);
        var unchangedSecond = manager.Get(second.Id);

        Assert.AreEqual("updated.azure-devices.net", updatedFirst.Hostname);
        Assert.IsTrue(updatedFirst.HasActivationKey);
        Assert.AreEqual("second.azure-devices.net", unchangedSecond.Hostname);
        Assert.IsTrue(unchangedSecond.HasActivationKey);
        Assert.AreEqual("shared-cloud-id", updatedFirst.CloudDeviceId);
        Assert.AreEqual("shared-cloud-id", unchangedSecond.CloudDeviceId);
    }

    [TestMethod]
    public async Task Activation_keys_survive_manager_restart()
    {
        var store = new InMemoryConfigurationStore();
        var manager = new DeviceManager(store, new TelemetryTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);
        var device = await manager.CreateAsync(
            Request("Persistent Cloud Device", "persistent-cloud-id", "persistent.azure-devices.net", "persistent-secret"),
            CancellationToken.None);

        var restarted = new DeviceManager(store, new TelemetryTransportFactory());
        await restarted.InitializeAsync(CancellationToken.None);

        Assert.IsTrue(restarted.Get(device.Id).HasActivationKey);
    }

    [TestMethod]
    public async Task Mqtt_settings_and_password_survive_blank_edits_and_anonymous_clears_credentials()
    {
        var manager = new DeviceManager(new InMemoryConfigurationStore(), new TelemetryTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);
        var request = new UpsertDeviceRequest
        {
            Name = "On-prem PLC",
            Transport = DeviceTransport.WagoPlc,
            Hostname = "mqtt.local",
            CloudDeviceId = "simulated-plc-01",
            MqttPort = 1884,
            MqttUsername = "simulator",
            MqttPassword = "mqtt-secret",
            MqttUseTls = true,
            TelemetryIntervalMs = 500,
            Tags = TagDefinition.CreateDefaults()
        };
        var device = await manager.CreateAsync(request, CancellationToken.None);

        request.MqttPassword = string.Empty;
        var updated = await manager.UpdateAsync(device.Id, request, CancellationToken.None);

        Assert.AreEqual(1884, updated.MqttPort);
        Assert.IsTrue(updated.MqttUseTls);
        Assert.IsTrue(updated.HasMqttPassword);
        Assert.IsFalse(JsonSerializer.Serialize(updated).Contains("mqtt-secret", StringComparison.Ordinal));

        request.MqttUsername = string.Empty;
        var anonymous = await manager.UpdateAsync(device.Id, request, CancellationToken.None);
        Assert.IsFalse(anonymous.HasMqttPassword);
    }

    private static UpsertDeviceRequest Request(
        string name,
        string cloudDeviceId,
        string hostname = "wagocloud.azure-devices.net",
        string activationKey = "device-secret") => new()
    {
        Name = name,
        Transport = DeviceTransport.WagoCloud,
        Hostname = hostname,
        CloudDeviceId = cloudDeviceId,
        ActivationKey = activationKey,
        TelemetryIntervalMs = 500,
        Tags = TagDefinition.CreateDefaults()
    };

    private sealed class FakeTransportFactory : TelemetryTransportFactory
    {
        public override ITelemetryTransport Create(DeviceDefinition device) => new FakeTelemetryTransport();
    }

    private sealed class FakeTelemetryTransport : ITelemetryTransport
    {
        public Task ConnectAsync(DeviceDefinition device, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task PublishAsync(
            DeviceDefinition device,
            TelemetrySample sample,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class InMemoryConfigurationStore : ISimulatorConfigurationStore
    {
        private IReadOnlyList<DeviceDefinition> _devices = [];

        public Task<IReadOnlyList<DeviceDefinition>> LoadDevicesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_devices);

        public Task SaveDevicesAsync(
            IReadOnlyCollection<DeviceDefinition> devices,
            CancellationToken cancellationToken)
        {
            _devices = devices.Select(device => device.Clone()).ToArray();
            return Task.CompletedTask;
        }
    }
}

[TestClass]
public sealed class SqliteConfigurationStoreTests
{
    [TestMethod]
    public async Task Devices_tags_hostname_and_activation_key_roundtrip_through_sqlite()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = CreateStore(directory, out var connectionString);
            var device = DeviceDefinition.Create("SQLite device");
            device.Transport = DeviceTransport.WagoCloud;
            device.CloudDeviceId = "sqlite-device";
            device.Hostname = "device-specific.azure-devices.net";
            device.ActivationKey = "persist-this-device-key";

            await store.SaveDevicesAsync([device], CancellationToken.None);

            var loaded = (await store.LoadDevicesAsync(CancellationToken.None)).Single();

            Assert.HasCount(4, loaded.Tags);
            Assert.AreEqual("sqlite-device", loaded.CloudDeviceId);
            Assert.AreEqual("device-specific.azure-devices.net", loaded.Hostname);
            Assert.AreEqual("persist-this-device-key", loaded.ActivationKey);
            await AssertTableDoesNotExist(connectionString, "Subscriptions");
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Wago_plc_mqtt_settings_and_password_roundtrip_through_sqlite()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = CreateStore(directory, out _);
            var device = DeviceDefinition.Create("SQLite PLC");
            device.Transport = DeviceTransport.WagoPlc;
            device.Hostname = "mqtt.local";
            device.CloudDeviceId = "sqlite-plc-01";
            device.MqttPort = 8883;
            device.MqttUsername = "plc-user";
            device.MqttPassword = "persist-this-mqtt-password";
            device.MqttUseTls = true;

            await store.SaveDevicesAsync([device], CancellationToken.None);

            var loaded = (await store.LoadDevicesAsync(CancellationToken.None)).Single();
            Assert.AreEqual(DeviceTransport.WagoPlc, loaded.Transport);
            Assert.AreEqual(8883, loaded.MqttPort);
            Assert.AreEqual("plc-user", loaded.MqttUsername);
            Assert.AreEqual("persist-this-mqtt-password", loaded.MqttPassword);
            Assert.IsTrue(loaded.MqttUseTls);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Existing_json_devices_are_imported_once()
    {
        var directory = CreateTempDirectory();
        try
        {
            var appData = Path.Combine(directory, "App_Data");
            Directory.CreateDirectory(appData);
            var device = DeviceDefinition.Create("Legacy JSON device");
            var previewDevice = DeviceDefinition.Create("Legacy preview device");
            var json = JsonSerializer.Serialize(new object[]
            {
                new
                {
                    id = previewDevice.Id,
                    name = previewDevice.Name,
                    transport = "preview",
                    hostname = "legacy.azure-devices.net",
                    cloudDeviceId = "",
                    telemetryIntervalMs = 5000,
                    collectionId = 0,
                    collectionName = "ProcessData",
                    orderNumber = "750-8202",
                    firmwareVersion = "04.06.10",
                    tags = previewDevice.Tags
                },
                new
                {
                    id = device.Id,
                    name = device.Name,
                    transport = "wagoCloud",
                    hostname = "legacy.azure-devices.net",
                    cloudDeviceId = "legacy-cloud-device",
                    activationKey = "legacy-secret",
                    telemetryIntervalMs = 5000,
                    collectionId = 0,
                    collectionName = "ProcessData",
                    orderNumber = "750-8202",
                    firmwareVersion = "04.06.10",
                    tags = device.Tags
                }
            });
            await File.WriteAllTextAsync(Path.Combine(appData, "devices.json"), json);
            var store = CreateStore(directory, out _);

            var firstLoad = await store.LoadDevicesAsync(CancellationToken.None);
            var secondLoad = await store.LoadDevicesAsync(CancellationToken.None);

            Assert.HasCount(1, firstLoad);
            Assert.HasCount(1, secondLoad);
            Assert.AreEqual("Legacy JSON device", firstLoad[0].Name);
            Assert.AreEqual(DeviceTransport.WagoCloud, firstLoad[0].Transport);
            Assert.HasCount(4, firstLoad[0].Tags);
            Assert.AreEqual("legacy.azure-devices.net", firstLoad[0].Hostname);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Migration_moves_shared_hostname_to_devices_and_drops_subscription_table()
    {
        var directory = CreateTempDirectory();
        try
        {
            var connectionString = $"Data Source={Path.Combine(directory, "simulator.db")}";
            var options = new DbContextOptionsBuilder<SimulatorDbContext>()
                .UseSqlite(connectionString)
                .Options;
            var deviceId = Guid.NewGuid();
            var previewId = Guid.NewGuid();

            await using (var context = new SimulatorDbContext(options))
            {
                await context.Database.MigrateAsync("20261222023934_InitialCreate");
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Devices
                        (Id, Name, Transport, CloudDeviceId, TelemetryIntervalMs, CollectionId,
                         CollectionName, OrderNumber, FirmwareVersion)
                    VALUES
                        ({deviceId}, 'Upgraded device', 'WagoCloud', 'cloud-device', 5000, 0,
                         'ProcessData', '750-8202', '04.06.10'),
                        ({previewId}, 'Removed preview device', 'Preview', '', 5000, 0,
                         'ProcessData', '750-8202', '04.06.10')
                    """);
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Subscriptions (Id, Hostname)
                    VALUES (1, {"shared-before-upgrade.azure-devices.net"})
                    """);
            }

            var store = new SqliteConfigurationStore(
                new TestDbContextFactory(options),
                new TestHostEnvironment(directory));
            var loaded = (await store.LoadDevicesAsync(CancellationToken.None)).Single();

            Assert.AreEqual(deviceId, loaded.Id);
            Assert.AreEqual(DeviceTransport.WagoCloud, loaded.Transport);
            Assert.AreEqual("shared-before-upgrade.azure-devices.net", loaded.Hostname);
            Assert.AreEqual(1883, loaded.MqttPort);
            Assert.AreEqual(string.Empty, loaded.MqttPassword);
            await AssertTableDoesNotExist(connectionString, "Subscriptions");
        }
        finally
        {
            Cleanup(directory);
        }
    }


    private static SqliteConfigurationStore CreateStore(string directory, out string connectionString)
    {
        connectionString = $"Data Source={Path.Combine(directory, "simulator.db")}";
        var options = new DbContextOptionsBuilder<SimulatorDbContext>()
            .UseSqlite(connectionString)
            .Options;
        return new SqliteConfigurationStore(
            new TestDbContextFactory(options),
            new TestHostEnvironment(directory));
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wago-simulator-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static async Task AssertTableDoesNotExist(string connectionString, string table)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $table";
        command.Parameters.AddWithValue("$table", table);
        Assert.AreEqual(0L, await command.ExecuteScalarAsync());
    }

    private static void Cleanup(string directory)
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private sealed class TestDbContextFactory(DbContextOptions<SimulatorDbContext> options)
        : IDbContextFactory<SimulatorDbContext>
    {
        public SimulatorDbContext CreateDbContext() => new(options);

        public Task<SimulatorDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SimulatorDbContext(options));
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "WagoCloudDeviceSimulator.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
