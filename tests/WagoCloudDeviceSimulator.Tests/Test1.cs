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
        var node = new ServerNodeDefinition { Transport = DeviceTransport.WagoPlc };

        Assert.IsInstanceOfType<WagoPlcTelemetryTransport>(new TelemetryTransportFactory().Create(node));
    }

    [TestMethod]
    public void Factory_selects_direct_mqtt_for_wago_plc_saas()
    {
        var node = new ServerNodeDefinition { Transport = DeviceTransport.WagoPlcSaas };

        Assert.IsInstanceOfType<WagoPlcTelemetryTransport>(new TelemetryTransportFactory().Create(node));
    }
}

[TestClass]
public sealed class DeviceValidatorTests
{
    [TestMethod]
    public void Cloud_device_requires_its_own_activation_key_when_starting()
    {
        var node = new ServerNodeDefinition { Transport = DeviceTransport.WagoCloud };
        var device = DeviceDefinition.Create("Cloud device");
        device.NodeId = node.Id;
        device.CloudDeviceId = "cloud-device-1";

        Assert.ThrowsExactly<ValidationException>(() =>
            DeviceValidator.Validate(device, node, requireCredentials: true));
    }

    [TestMethod]
    public void Wago_plc_requires_a_topic_safe_name_without_a_client_id()
    {
        var node = new ServerNodeDefinition
        {
            Transport = DeviceTransport.WagoPlc,
            Hostname = "mqtt.local",
            MqttPort = 1883
        };
        var device = DeviceDefinition.Create("PLC device");
        device.NodeId = node.Id;
        foreach (var character in new[] { '/', '+', '#', '\0' })
        {
            device.Name = $"plc{character}invalid";
            Assert.ThrowsExactly<ValidationException>(() => DeviceValidator.Validate(device, node));
        }

        device.Name = "PLC 01";
        DeviceValidator.Validate(device, node);
    }

    [TestMethod]
    public void Wago_plc_requires_an_mqtt_password_when_credentials_are_required()
    {
        var node = new ServerNodeDefinition
        {
            Transport = DeviceTransport.WagoPlc,
            Hostname = "mqtt.local",
            MqttPort = 1883
        };
        var device = DeviceDefinition.Create("PLC device");
        device.NodeId = node.Id;
        device.CloudDeviceId = "plc-01";

        Assert.ThrowsExactly<ValidationException>(() =>
            DeviceValidator.Validate(device, node, requireCredentials: true));

        device.MqttPassword = "mqtt-secret";
        DeviceValidator.Validate(device, node, requireCredentials: true);
    }

    [TestMethod]
    public void Wago_plc_saas_node_requires_tenant_and_uses_tenant_prefixed_mqtt_username()
    {
        var node = new ServerNodeDefinition
        {
            Transport = DeviceTransport.WagoPlcSaas,
            Hostname = "saas.mqtt.local",
            MqttPort = 8883
        };

        Assert.ThrowsExactly<ValidationException>(() => ServerNodeValidator.Validate(node));

        node.TenantId = "tenant/one";
        Assert.ThrowsExactly<ValidationException>(() => ServerNodeValidator.Validate(node));

        node.TenantId = new string('a', 129);
        Assert.ThrowsExactly<ValidationException>(() => ServerNodeValidator.Validate(node));

        node.TenantId = "tenant-42";
        ServerNodeValidator.Validate(node);

        var device = DeviceDefinition.Create("PLC SaaS");
        device.NodeId = node.Id;
        device.MqttPassword = "mqtt-secret";
        DeviceValidator.Validate(device, node, requireCredentials: true);
        Assert.AreEqual("tenant-42/PLC SaaS", WagoPlcTelemetryTransport.BuildMqttUsername(device, node));

        var onPremiseNode = new ServerNodeDefinition { Transport = DeviceTransport.WagoPlc };
        Assert.AreEqual("PLC SaaS", WagoPlcTelemetryTransport.BuildMqttUsername(device, onPremiseNode));

        device.MqttPassword = string.Empty;
        Assert.ThrowsExactly<ValidationException>(() =>
            DeviceValidator.Validate(device, node, requireCredentials: true));
    }

    [TestMethod]
    public void Server_node_requires_a_valid_endpoint_and_plc_port()
    {
        var invalidNode = new ServerNodeDefinition
        {
            Transport = DeviceTransport.WagoPlc,
            Hostname = "mqtt.local",
            MqttPort = 0
        };
        Assert.ThrowsExactly<ValidationException>(() => ServerNodeValidator.Validate(invalidNode));

        invalidNode.MqttPort = 1883;
        ServerNodeValidator.Validate(invalidNode);
    }

    [TestMethod]
    public void Duplicate_tag_names_are_rejected_case_insensitively()
    {
        var node = new ServerNodeDefinition { Transport = DeviceTransport.WagoCloud };
        var device = DeviceDefinition.Create("Invalid device");
        device.NodeId = node.Id;
        device.CloudDeviceId = "invalid-device";
        device.Tags =
        [
            new TagDefinition { Name = "Temperature" },
            new TagDefinition { Name = "temperature" }
        ];

        Assert.ThrowsExactly<ValidationException>(() => DeviceValidator.Validate(device, node));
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
        var node = await CreateCloudNodeAsync(manager, "shared.azure-devices.net");

        var first = await manager.CreateAsync(Request(node.Id, "Test Line A", "test-device-a"), CancellationToken.None);
        var second = await manager.CreateAsync(Request(node.Id, "Test Line B", "test-device-b"), CancellationToken.None);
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
        var firstNode = await CreateCloudNodeAsync(manager, "first.azure-devices.net");
        var secondNode = await CreateCloudNodeAsync(manager, "second.azure-devices.net");

        var first = await manager.CreateAsync(
            Request(firstNode.Id, "Cloud Line A", "shared-cloud-id", "first-secret"),
            CancellationToken.None);
        var second = await manager.CreateAsync(
            Request(secondNode.Id, "Cloud Line B", "shared-cloud-id", "second-secret"),
            CancellationToken.None);

        var updatedFirst = await manager.UpdateAsync(
            first.Id,
            Request(firstNode.Id, "Cloud Line A", "shared-cloud-id", string.Empty),
            CancellationToken.None);
        var unchangedSecond = manager.Get(second.Id);

        Assert.AreEqual(firstNode.Id, updatedFirst.NodeId);
        Assert.IsTrue(updatedFirst.HasActivationKey);
        Assert.AreEqual(secondNode.Id, unchangedSecond.NodeId);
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
        var node = await CreateCloudNodeAsync(manager, "persistent.azure-devices.net");
        var device = await manager.CreateAsync(
            Request(node.Id, "Persistent Cloud Device", "persistent-cloud-id", "persistent-secret"),
            CancellationToken.None);

        var restarted = new DeviceManager(store, new TelemetryTransportFactory());
        await restarted.InitializeAsync(CancellationToken.None);

        Assert.IsTrue(restarted.Get(device.Id).HasActivationKey);
        Assert.AreEqual(node.Id, restarted.Get(device.Id).NodeId);
        Assert.HasCount(1, restarted.GetNodes());
    }

    [TestMethod]
    public async Task Mqtt_password_survives_blank_edits_and_is_required()
    {
        var manager = new DeviceManager(new InMemoryConfigurationStore(), new TelemetryTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);
        var node = await manager.CreateNodeAsync(new UpsertServerNodeRequest
        {
            Transport = DeviceTransport.WagoPlc,
            Hostname = "mqtt.local",
            MqttPort = 1884,
            MqttUseTls = true
        }, CancellationToken.None);
        var request = new UpsertDeviceRequest
        {
            NodeId = node.Id,
            Name = "On-prem PLC",
            MqttPassword = "mqtt-secret",
            TelemetryIntervalMs = 500,
            Tags = TagDefinition.CreateDefaults()
        };
        var device = await manager.CreateAsync(request, CancellationToken.None);

        request.MqttPassword = string.Empty;
        var updated = await manager.UpdateAsync(device.Id, request, CancellationToken.None);

        Assert.AreEqual(node.Id, updated.NodeId);
        Assert.AreEqual(1884, manager.GetNode(node.Id).MqttPort);
        Assert.IsTrue(manager.GetNode(node.Id).MqttUseTls);
        Assert.IsTrue(updated.HasMqttPassword);
        Assert.IsFalse(JsonSerializer.Serialize(updated).Contains("mqtt-secret", StringComparison.Ordinal));

        var missingPassword = new UpsertDeviceRequest
        {
            NodeId = node.Id,
            Name = "PLC without password",
            CloudDeviceId = "simulated-plc-02",
            TelemetryIntervalMs = 500,
            Tags = TagDefinition.CreateDefaults()
        };
        await Assert.ThrowsExactlyAsync<ValidationException>(() =>
            manager.CreateAsync(missingPassword, CancellationToken.None));
    }

    [TestMethod]
    public async Task Saas_node_tenant_and_device_password_are_preserved_and_required()
    {
        var manager = new DeviceManager(new InMemoryConfigurationStore(), new TelemetryTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);
        var node = await manager.CreateNodeAsync(new UpsertServerNodeRequest
        {
            Transport = DeviceTransport.WagoPlcSaas,
            Hostname = "saas.mqtt.local",
            MqttPort = 8883,
            MqttUseTls = true,
            TenantId = "tenant-42"
        }, CancellationToken.None);
        var request = new UpsertDeviceRequest
        {
            NodeId = node.Id,
            Name = "SaaS PLC",
            MqttPassword = "saas-secret",
            TelemetryIntervalMs = 500,
            Tags = TagDefinition.CreateDefaults()
        };

        var device = await manager.CreateAsync(request, CancellationToken.None);

        Assert.AreEqual(node.Id, device.NodeId);
        Assert.AreEqual("tenant-42", node.TenantId);
        Assert.AreEqual(string.Empty, device.CloudDeviceId);
        Assert.IsTrue(device.HasMqttPassword);
        Assert.IsFalse(JsonSerializer.Serialize(device).Contains("saas-secret", StringComparison.Ordinal));

        request.MqttPassword = string.Empty;
        var updated = await manager.UpdateAsync(device.Id, request, CancellationToken.None);

        Assert.IsTrue(updated.HasMqttPassword);

        var updatedNode = await manager.UpdateNodeAsync(node.Id, new UpsertServerNodeRequest
        {
            Transport = DeviceTransport.WagoPlcSaas,
            Hostname = "saas.mqtt.local",
            MqttPort = 8883,
            MqttUseTls = true,
            TenantId = "tenant-99"
        }, CancellationToken.None);
        Assert.AreEqual("tenant-99", updatedNode.TenantId);
        Assert.IsTrue(manager.Get(device.Id).HasMqttPassword);

        var otherTenantNode = await manager.CreateNodeAsync(new UpsertServerNodeRequest
        {
            Transport = DeviceTransport.WagoPlcSaas,
            Hostname = "saas.mqtt.local",
            MqttPort = 8883,
            MqttUseTls = true,
            TenantId = "tenant-42"
        }, CancellationToken.None);
        Assert.AreNotEqual(node.Id, otherTenantNode.Id);

        await Assert.ThrowsExactlyAsync<ValidationException>(() =>
            manager.CreateNodeAsync(new UpsertServerNodeRequest
            {
                Transport = DeviceTransport.WagoPlcSaas,
                Hostname = "saas-other.mqtt.local",
                MqttPort = 8883,
                TenantId = string.Empty
            }, CancellationToken.None));

        await Assert.ThrowsExactlyAsync<ValidationException>(() =>
            manager.UpdateNodeAsync(node.Id, new UpsertServerNodeRequest
            {
                Transport = DeviceTransport.WagoPlcSaas,
                Hostname = "saas.mqtt.local",
                MqttPort = 8883,
                MqttUseTls = true,
                TenantId = string.Empty
            }, CancellationToken.None));
    }

    [TestMethod]
    public async Task Wago_plc_without_saved_password_cannot_start_or_be_updated_blank()
    {
        var node = new ServerNodeDefinition
        {
            Transport = DeviceTransport.WagoPlc,
            Hostname = "mqtt.local"
        };
        var device = DeviceDefinition.Create("Legacy PLC");
        device.NodeId = node.Id;
        device.CloudDeviceId = "legacy-plc";
        var store = new InMemoryConfigurationStore();
        await store.SaveAsync([node], [device], CancellationToken.None);
        var manager = new DeviceManager(store, new FakeTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);

        await Assert.ThrowsExactlyAsync<ValidationException>(() =>
            manager.StartAsync(device.Id, CancellationToken.None));

        var update = new UpsertDeviceRequest
        {
            NodeId = node.Id,
            Name = device.Name,
            CloudDeviceId = device.CloudDeviceId,
            TelemetryIntervalMs = 500,
            Tags = TagDefinition.CreateDefaults()
        };
        await Assert.ThrowsExactlyAsync<ValidationException>(() =>
            manager.UpdateAsync(device.Id, update, CancellationToken.None));
    }

    [TestMethod]
    public async Task Updating_node_endpoint_recreates_child_runtimes_and_preserves_device_settings()
    {
        var store = new InMemoryConfigurationStore();
        var manager = new DeviceManager(store, new FakeTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);
        var node = await CreateCloudNodeAsync(manager, "old.azure-devices.net");
        var device = await manager.CreateAsync(
            Request(node.Id, "Cloud A", "cloud-a", "secret-a"),
            CancellationToken.None);
        await manager.StartAsync(device.Id, CancellationToken.None);

        var updatedNode = await manager.UpdateNodeAsync(node.Id, new UpsertServerNodeRequest
        {
            Transport = DeviceTransport.WagoCloud,
            Hostname = "new.azure-devices.net"
        }, CancellationToken.None);

        Assert.AreEqual("new.azure-devices.net", updatedNode.Hostname);
        var after = manager.Get(device.Id);
        Assert.AreEqual(DeviceStatus.Stopped, after.Status);
        Assert.AreEqual(node.Id, after.NodeId);
        Assert.IsTrue(after.HasActivationKey);
        Assert.AreEqual("cloud-a", after.CloudDeviceId);

        var restarted = new DeviceManager(store, new FakeTransportFactory());
        await restarted.InitializeAsync(CancellationToken.None);
        Assert.AreEqual("new.azure-devices.net", restarted.GetNode(node.Id).Hostname);
        Assert.IsTrue(restarted.Get(device.Id).HasActivationKey);

        await Assert.ThrowsExactlyAsync<ValidationException>(() => manager.UpdateNodeAsync(
            node.Id,
            new UpsertServerNodeRequest
            {
                Transport = DeviceTransport.WagoPlc,
                Hostname = "new.azure-devices.net"
            },
            CancellationToken.None));
    }

    [TestMethod]
    public async Task Creating_node_rejects_duplicate_endpoint()
    {
        var manager = new DeviceManager(new InMemoryConfigurationStore(), new FakeTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);
        await CreateCloudNodeAsync(manager, "hub.azure-devices.net");

        await Assert.ThrowsExactlyAsync<ValidationException>(() =>
            manager.CreateNodeAsync(new UpsertServerNodeRequest
            {
                Transport = DeviceTransport.WagoCloud,
                Hostname = "HUB.azure-devices.net"
            }, CancellationToken.None));
    }

    [TestMethod]
    public async Task Deleting_node_deletes_child_devices_and_persists_removal()
    {
        var store = new InMemoryConfigurationStore();
        var manager = new DeviceManager(store, new FakeTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);
        var node = await CreateCloudNodeAsync(manager, "delete.azure-devices.net");
        await manager.CreateAsync(Request(node.Id, "Cloud A", "cloud-a"), CancellationToken.None);
        await manager.CreateAsync(Request(node.Id, "Cloud B", "cloud-b"), CancellationToken.None);

        var deleted = await manager.DeleteNodeAsync(node.Id, CancellationToken.None);

        Assert.IsTrue(deleted);
        Assert.IsEmpty(manager.GetNodes());
        Assert.IsEmpty(manager.GetAll());
        Assert.IsFalse(await manager.DeleteNodeAsync(node.Id, CancellationToken.None));

        var restarted = new DeviceManager(store, new FakeTransportFactory());
        await restarted.InitializeAsync(CancellationToken.None);
        Assert.IsEmpty(restarted.GetNodes());
        Assert.IsEmpty(restarted.GetAll());
    }

    [TestMethod]
    public async Task Device_creation_requires_an_existing_node()
    {
        var manager = new DeviceManager(new InMemoryConfigurationStore(), new FakeTransportFactory());
        await manager.InitializeAsync(CancellationToken.None);

        await Assert.ThrowsExactlyAsync<ValidationException>(() =>
            manager.CreateAsync(Request(Guid.NewGuid(), "Orphan", "orphan-id"), CancellationToken.None));
    }

    private static async Task<ServerNodeDto> CreateCloudNodeAsync(DeviceManager manager, string hostname) =>
        await manager.CreateNodeAsync(new UpsertServerNodeRequest
        {
            Transport = DeviceTransport.WagoCloud,
            Hostname = hostname
        }, CancellationToken.None);

    private static UpsertDeviceRequest Request(
        Guid nodeId,
        string name,
        string cloudDeviceId,
        string activationKey = "device-secret") => new()
    {
        NodeId = nodeId,
        Name = name,
        CloudDeviceId = cloudDeviceId,
        ActivationKey = activationKey,
        TelemetryIntervalMs = 500,
        Tags = TagDefinition.CreateDefaults()
    };

    private sealed class FakeTransportFactory : TelemetryTransportFactory
    {
        public override ITelemetryTransport Create(ServerNodeDefinition node) => new FakeTelemetryTransport();
    }

    private sealed class FakeTelemetryTransport : ITelemetryTransport
    {
        public Task ConnectAsync(
            DeviceDefinition device,
            ServerNodeDefinition node,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task PublishAsync(
            DeviceDefinition device,
            TelemetrySample sample,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class InMemoryConfigurationStore : ISimulatorConfigurationStore
    {
        private IReadOnlyList<ServerNodeDefinition> _nodes = [];
        private IReadOnlyList<DeviceDefinition> _devices = [];

        public Task<SimulatorConfiguration> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new SimulatorConfiguration(
                _nodes.Select(node => node.Clone()).ToArray(),
                _devices.Select(device => device.Clone()).ToArray()));

        public Task SaveAsync(
            IReadOnlyCollection<ServerNodeDefinition> nodes,
            IReadOnlyCollection<DeviceDefinition> devices,
            CancellationToken cancellationToken)
        {
            _nodes = nodes.Select(node => node.Clone()).ToArray();
            _devices = devices.Select(device => device.Clone()).ToArray();
            return Task.CompletedTask;
        }
    }
}

[TestClass]
public sealed class SqliteConfigurationStoreTests
{
    [TestMethod]
    public async Task Nodes_devices_tags_and_activation_key_roundtrip_through_sqlite()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = CreateStore(directory, out var connectionString);
            var node = new ServerNodeDefinition
            {
                Transport = DeviceTransport.WagoCloud,
                Hostname = "device-specific.azure-devices.net"
            };
            var emptyNode = new ServerNodeDefinition
            {
                Transport = DeviceTransport.WagoCloud,
                Hostname = "empty.azure-devices.net"
            };
            var device = DeviceDefinition.Create("SQLite device");
            device.NodeId = node.Id;
            device.CloudDeviceId = "sqlite-device";
            device.ActivationKey = "persist-this-device-key";

            await store.SaveAsync([node, emptyNode], [device], CancellationToken.None);

            var configuration = await store.LoadAsync(CancellationToken.None);
            var loadedNode = configuration.Nodes.Single(candidate => candidate.Id == node.Id);
            var loaded = configuration.Devices.Single();

            Assert.HasCount(2, configuration.Nodes);
            Assert.HasCount(4, loaded.Tags);
            Assert.AreEqual(node.Id, loaded.NodeId);
            Assert.AreEqual("sqlite-device", loaded.CloudDeviceId);
            Assert.AreEqual(DeviceTransport.WagoCloud, loadedNode.Transport);
            Assert.AreEqual("device-specific.azure-devices.net", loadedNode.Hostname);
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
            var node = new ServerNodeDefinition
            {
                Transport = DeviceTransport.WagoPlc,
                Hostname = "mqtt.local",
                MqttPort = 8883,
                MqttUseTls = true
            };
            var device = DeviceDefinition.Create("SQLite PLC");
            device.NodeId = node.Id;
            device.CloudDeviceId = "sqlite-plc-01";
            device.MqttPassword = "persist-this-mqtt-password";

            await store.SaveAsync([node], [device], CancellationToken.None);

            var configuration = await store.LoadAsync(CancellationToken.None);
            var loadedNode = configuration.Nodes.Single();
            var loaded = configuration.Devices.Single();
            Assert.AreEqual(DeviceTransport.WagoPlc, loadedNode.Transport);
            Assert.AreEqual("mqtt.local", loadedNode.Hostname);
            Assert.AreEqual(8883, loadedNode.MqttPort);
            Assert.IsTrue(loadedNode.MqttUseTls);
            Assert.AreEqual(node.Id, loaded.NodeId);
            Assert.AreEqual("SQLite PLC", loaded.Name);
            Assert.AreEqual("persist-this-mqtt-password", loaded.MqttPassword);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Wago_plc_saas_tenant_and_password_roundtrip_through_sqlite()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = CreateStore(directory, out _);
            var node = new ServerNodeDefinition
            {
                Transport = DeviceTransport.WagoPlcSaas,
                Hostname = "saas.mqtt.local",
                MqttPort = 8883,
                MqttUseTls = true,
                TenantId = "tenant-42"
            };
            var device = DeviceDefinition.Create("SQLite SaaS PLC");
            device.NodeId = node.Id;
            device.MqttPassword = "persist-saas-password";

            await store.SaveAsync([node], [device], CancellationToken.None);

            var configuration = await store.LoadAsync(CancellationToken.None);
            var loadedNode = configuration.Nodes.Single();
            var loaded = configuration.Devices.Single();

            Assert.AreEqual(DeviceTransport.WagoPlcSaas, loadedNode.Transport);
            Assert.AreEqual("saas.mqtt.local", loadedNode.Hostname);
            Assert.AreEqual(8883, loadedNode.MqttPort);
            Assert.IsTrue(loadedNode.MqttUseTls);
            Assert.AreEqual("tenant-42", loadedNode.TenantId);
            Assert.AreEqual("SQLite SaaS PLC", loaded.Name);
            Assert.AreEqual("persist-saas-password", loaded.MqttPassword);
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

            var firstLoad = await store.LoadAsync(CancellationToken.None);
            var secondLoad = await store.LoadAsync(CancellationToken.None);

            Assert.HasCount(1, firstLoad.Nodes);
            Assert.HasCount(1, firstLoad.Devices);
            Assert.HasCount(1, secondLoad.Nodes);
            Assert.HasCount(1, secondLoad.Devices);
            var node = firstLoad.Nodes[0];
            var loaded = firstLoad.Devices[0];
            Assert.AreEqual(device.Id, loaded.Id);
            Assert.AreEqual(node.Id, loaded.NodeId);
            Assert.AreEqual("Legacy JSON device", loaded.Name);
            Assert.AreEqual(DeviceTransport.WagoCloud, node.Transport);
            Assert.AreEqual("legacy.azure-devices.net", node.Hostname);
            Assert.AreEqual("legacy-secret", loaded.ActivationKey);
            Assert.HasCount(4, loaded.Tags);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Legacy_plc_json_imports_password_and_ignores_username()
    {
        var directory = CreateTempDirectory();
        try
        {
            var appData = Path.Combine(directory, "App_Data");
            Directory.CreateDirectory(appData);
            var device = DeviceDefinition.Create("Legacy PLC device");
            var json = JsonSerializer.Serialize(new object[]
            {
                new
                {
                    id = device.Id,
                    name = device.Name,
                    transport = "wagoPlc",
                    hostname = "broker.legacy.local",
                    cloudDeviceId = "legacy-plc-01",
                    mqttPort = 1884,
                    mqttUsername = "ignored-legacy-username",
                    mqttPassword = "legacy-mqtt-password",
                    mqttUseTls = true,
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

            var configuration = await store.LoadAsync(CancellationToken.None);

            Assert.HasCount(1, configuration.Nodes);
            Assert.HasCount(1, configuration.Devices);
            var node = configuration.Nodes[0];
            var loaded = configuration.Devices[0];
            Assert.AreEqual(DeviceTransport.WagoPlc, node.Transport);
            Assert.AreEqual("broker.legacy.local", node.Hostname);
            Assert.AreEqual(1884, node.MqttPort);
            Assert.IsTrue(node.MqttUseTls);
            Assert.AreEqual(device.Id, loaded.Id);
            Assert.AreEqual(node.Id, loaded.NodeId);
            Assert.AreEqual("Legacy PLC device", loaded.Name);
            Assert.AreEqual("legacy-mqtt-password", loaded.MqttPassword);
            Assert.HasCount(4, loaded.Tags);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Migration_moves_shared_hostname_to_nodes_and_drops_subscription_table()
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
            var configuration = await store.LoadAsync(CancellationToken.None);
            var loadedNode = configuration.Nodes.Single();
            var loaded = configuration.Devices.Single();

            Assert.AreEqual(deviceId, loaded.Id);
            Assert.AreEqual(loadedNode.Id, loaded.NodeId);
            Assert.AreEqual(DeviceTransport.WagoCloud, loadedNode.Transport);
            Assert.AreEqual("shared-before-upgrade.azure-devices.net", loadedNode.Hostname);
            Assert.AreEqual(1883, loadedNode.MqttPort);
            Assert.IsFalse(loadedNode.MqttUseTls);
            Assert.AreEqual(string.Empty, loaded.MqttPassword);
            await AssertTableDoesNotExist(connectionString, "Subscriptions");
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Migration_groups_existing_devices_into_nodes_and_preserves_credentials()
    {
        var directory = CreateTempDirectory();
        try
        {
            var connectionString = $"Data Source={Path.Combine(directory, "simulator.db")}";
            var options = new DbContextOptionsBuilder<SimulatorDbContext>()
                .UseSqlite(connectionString)
                .Options;
            var cloudOneId = Guid.NewGuid();
            var cloudTwoId = Guid.NewGuid();
            var plcOneId = Guid.NewGuid();
            var plcTwoId = Guid.NewGuid();
            var plcTlsId = Guid.NewGuid();

            await using (var context = new SimulatorDbContext(options))
            {
                await context.Database.MigrateAsync("20261225054233_RemovePreviewTransport");
                await InsertDeviceAsync(context, cloudOneId, "Cloud one", "WagoCloud", "Shared.azure-devices.net", "cloud-1", "cloud-key-1", 1883, "", "", false);
                await InsertDeviceAsync(context, cloudTwoId, "Cloud two", "WagoCloud", "shared.azure-devices.net", "cloud-2", "cloud-key-2", 1883, "", "", false);
                await InsertDeviceAsync(context, plcOneId, "PLC one", "WagoPlc", "Broker.Local", "plc-1", "", 1883, "plc-user-1", "plc-pass-1", false);
                await InsertDeviceAsync(context, plcTwoId, "PLC two", "WagoPlc", "broker.local", "plc-2", "", 1883, "plc-user-2", "plc-pass-2", false);
                await InsertDeviceAsync(context, plcTlsId, "PLC TLS", "WagoPlc", "broker.local", "plc-tls", "", 8883, "plc-user-tls", "plc-pass-tls", true);
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Tags
                        (DeviceDefinitionId, Name, Unit, ValueType, Signal, Minimum, Maximum,
                         PeriodSeconds, ConstantValue, TextValue)
                    VALUES
                        ({plcOneId}, 'Temperature', '°C', 'Real', 'Sine', 0, 100, 60, 0, '')
                    """);
            }

            var store = new SqliteConfigurationStore(
                new TestDbContextFactory(options),
                new TestHostEnvironment(directory));
            var configuration = await store.LoadAsync(CancellationToken.None);

            Assert.HasCount(3, configuration.Nodes);
            Assert.HasCount(5, configuration.Devices);

            var cloudOne = configuration.Devices.Single(device => device.Id == cloudOneId);
            var cloudTwo = configuration.Devices.Single(device => device.Id == cloudTwoId);
            Assert.AreEqual(cloudOne.NodeId, cloudTwo.NodeId);
            var cloudNode = configuration.Nodes.Single(node => node.Id == cloudOne.NodeId);
            Assert.AreEqual(DeviceTransport.WagoCloud, cloudNode.Transport);
            Assert.AreEqual("shared.azure-devices.net", cloudNode.Hostname, ignoreCase: true);
            Assert.AreEqual("cloud-key-1", cloudOne.ActivationKey);
            Assert.AreEqual("cloud-key-2", cloudTwo.ActivationKey);

            var plcOne = configuration.Devices.Single(device => device.Id == plcOneId);
            var plcTwo = configuration.Devices.Single(device => device.Id == plcTwoId);
            Assert.AreEqual(plcOne.NodeId, plcTwo.NodeId);
            var tcpNode = configuration.Nodes.Single(node => node.Id == plcOne.NodeId);
            Assert.AreEqual(DeviceTransport.WagoPlc, tcpNode.Transport);
            Assert.AreEqual("broker.local", tcpNode.Hostname, ignoreCase: true);
            Assert.AreEqual(1883, tcpNode.MqttPort);
            Assert.IsFalse(tcpNode.MqttUseTls);
            Assert.AreEqual("PLC one", plcOne.Name);
            Assert.AreEqual(string.Empty, tcpNode.TenantId);
            Assert.AreEqual("plc-pass-1", plcOne.MqttPassword);
            Assert.HasCount(1, plcOne.Tags);
            Assert.AreEqual("Temperature", plcOne.Tags[0].Name);
            Assert.AreEqual(TagValueType.Real, plcOne.Tags[0].ValueType);
            Assert.AreEqual("PLC two", plcTwo.Name);
            Assert.AreEqual("plc-pass-2", plcTwo.MqttPassword);

            var plcTls = configuration.Devices.Single(device => device.Id == plcTlsId);
            var tlsNode = configuration.Nodes.Single(node => node.Id == plcTls.NodeId);
            Assert.AreNotEqual(plcOne.NodeId, plcTls.NodeId);
            Assert.AreEqual(8883, tlsNode.MqttPort);
            Assert.IsTrue(tlsNode.MqttUseTls);
            Assert.AreEqual("plc-pass-tls", plcTls.MqttPassword);
            await AssertColumnDoesNotExist(connectionString, "Devices", "MqttUsername");
            await AssertColumnDoesNotExist(connectionString, "Devices", "TenantId");
            await AssertColumnExists(connectionString, "Nodes", "TenantId");
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [TestMethod]
    public async Task Migration_moves_saas_tenant_from_devices_to_nodes()
    {
        var directory = CreateTempDirectory();
        try
        {
            var connectionString = $"Data Source={Path.Combine(directory, "simulator.db")}";
            var options = new DbContextOptionsBuilder<SimulatorDbContext>()
                .UseSqlite(connectionString)
                .Options;
            var nodeId = Guid.NewGuid();
            var deviceId = Guid.NewGuid();

            await using (var context = new SimulatorDbContext(options))
            {
                await context.Database.MigrateAsync("20261229140453_AddWagoPlcSaasTenant");
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Nodes (Id, Transport, Hostname, MqttPort, MqttUseTls)
                    VALUES ({nodeId}, 'WagoPlcSaas', 'saas.mqtt.local', 8883, 1)
                    """);
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Devices
                        (Id, NodeId, Name, CloudDeviceId, ActivationKey, MqttPassword,
                         TelemetryIntervalMs, CollectionId, CollectionName, OrderNumber,
                         FirmwareVersion, TenantId)
                    VALUES
                        ({deviceId}, {nodeId}, 'SaaS PLC', '', '', 'saas-pass',
                         5000, 0, 'ProcessData', '750-8202', '04.06.10', 'tenant-42')
                    """);
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Tags
                        (DeviceDefinitionId, Name, Unit, ValueType, Signal, Minimum, Maximum,
                         PeriodSeconds, ConstantValue, TextValue)
                    VALUES
                        ({deviceId}, 'Temperature', '°C', 'Real', 'Sine', 0, 100, 60, 0, '')
                    """);
            }

            var store = CreateStore(directory, out _);
            var configuration = await store.LoadAsync(CancellationToken.None);

            Assert.HasCount(1, configuration.Nodes);
            Assert.HasCount(1, configuration.Devices);
            var node = configuration.Nodes.Single();
            var device = configuration.Devices.Single();
            Assert.AreEqual(nodeId, node.Id);
            Assert.AreEqual(DeviceTransport.WagoPlcSaas, node.Transport);
            Assert.AreEqual("tenant-42", node.TenantId);
            Assert.AreEqual(deviceId, device.Id);
            Assert.AreEqual(nodeId, device.NodeId);
            Assert.AreEqual("saas-pass", device.MqttPassword);
            Assert.HasCount(1, device.Tags);
            await AssertColumnDoesNotExist(connectionString, "Devices", "TenantId");
            await AssertColumnExists(connectionString, "Nodes", "TenantId");
        }
        finally
        {
            Cleanup(directory);
        }
    }

    private static Task InsertDeviceAsync(
        SimulatorDbContext context,
        Guid id,
        string name,
        string transport,
        string hostname,
        string cloudDeviceId,
        string activationKey,
        int mqttPort,
        string mqttUsername,
        string mqttPassword,
        bool mqttUseTls) =>
        context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Devices
                (Id, Name, Transport, Hostname, CloudDeviceId, ActivationKey, MqttPort,
                 MqttUsername, MqttPassword, MqttUseTls, TelemetryIntervalMs, CollectionId,
                 CollectionName, OrderNumber, FirmwareVersion)
            VALUES
                ({id}, {name}, {transport}, {hostname}, {cloudDeviceId}, {activationKey}, {mqttPort},
                 {mqttUsername}, {mqttPassword}, {mqttUseTls}, 5000, 0,
                 'ProcessData', '750-8202', '04.06.10')
            """);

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

    private static async Task AssertColumnDoesNotExist(string connectionString, string table, string column)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name = $column";
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$column", column);
        Assert.AreEqual(0L, await command.ExecuteScalarAsync());
    }

    private static async Task AssertColumnExists(string connectionString, string table, string column)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name = $column";
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$column", column);
        Assert.AreEqual(1L, await command.ExecuteScalarAsync());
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
