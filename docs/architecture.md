# WAGO Cloud Device Simulator — Architecture

**Architecture status:** Implemented MVP  
**Primary artifact:** `WagoCloudDeviceSimulator.slnx`

## 1. Architectural overview

The solution is a single-host web application created from the **Angular and ASP.NET Core** project template. Angular provides the node- and device-management and live-monitoring UI. ASP.NET Core owns server node and device definitions, simulation runtimes, protocol serialization, persistence, and cloud connections.

Server nodes are persisted entities that own the transport and endpoint: an IoT Hub hostname for WAGO Cloud, or a broker hostname, port, TLS mode, and (for WAGO PLC (SaaS)) tenant ID for WAGO PLC and WAGO PLC (SaaS). Devices reference a server node and own their per-device identifiers and credentials.

Three transports implement the same boundary:

- **WAGO Cloud transport:** negotiates the WAGO Protocol and publishes JSON bodies through an Azure IoT Hub device client, using `MessageType` application properties.
- **WAGO PLC transport (`wagoPlc`):** negotiates the same protocol with an on-premise MQTT broker through MQTTnet. It uses direct MQTT topics for the message type and reuses the same JSON body builders.
- **WAGO PLC (SaaS) transport (`wagoPlcSaas`):** shares the MQTTnet transport with the on-premise WAGO PLC transport and the same node endpoint shape (broker hostname, port, optional system-trusted TLS, and required tenant ID), but authenticates as `{node.tenantId}/{device name}`.

```mermaid
flowchart LR
    User[Engineer / Tester] -->|HTTPS| Angular[Angular 22 UI]
    Angular -->|JSON /api/nodes, /api/devices| API[ASP.NET Core Controllers]
    API --> Manager[DeviceManager: nodes and devices]
    Manager --> Runtime[Independent DeviceRuntime per device bound to a server node]
    Runtime --> Signals[SignalGenerator]
    Runtime --> Wago[WagoCloudTelemetryTransport]
    Runtime --> Plc[WagoPlcTelemetryTransport: wagoPlc / wagoPlcSaas]
    Manager --> Store[SqliteConfigurationStore]
    Store --> EF[SimulatorDbContext]
    EF --> Database[(App_Data/simulator.db)]
    Wago --> Protocol[WagoProtocolMessages]
    Plc --> Protocol
    Plc --> Topics[WagoProtocolTopics]
    Protocol --> IoT[Azure IoT Hub MQTT/TLS]
    IoT --> Cloud[WAGO Cloud]
    Topics --> Broker[On-premise MQTT Broker]
    Broker --> Scada[WAGO SCADA / Cloud Application]
```

## 2. Technology decisions

| Decision | Choice | Rationale |
|---|---|---|
| Backend | ASP.NET Core 10 | Current .NET LTS baseline, dependency injection, hosted services, cancellation, and JSON APIs. |
| Frontend | Angular 22 standalone application | Matches the requested template and provides typed forms, HTTP services, and reactive polling. |
| Cloud client | `Microsoft.Azure.Devices.Client` 1.43 | Handles Azure IoT Hub device authentication, MQTT transport, message properties, and C2D receive flow. |
| MQTT broker client | `MQTTnet` 5.2 | Provides MQTT 3.1.1 connections for on-premise WAGO PLC and WAGO PLC (SaaS), authentication, optional TLS, subscriptions, and QoS 1 publication. |
| Real-time UI | Two-second HTTP polling | Adequate for MVP scale and avoids an additional WebSocket channel. |
| Persistence | EF Core 10 + SQLite | Relational node/device/tag storage, transactional writes, migrations, and a small single-file database. |
| Secret storage | Per-device values in SQLite | Restores cloud/MQTT credentials after restart while keeping them out of API responses; node endpoints are non-secret node fields. |
| Runtime model | One asynchronous loop per device, bound to a node snapshot | Natural lifecycle isolation, independent retry/cancellation, and node-level endpoint updates. |
| Testing | MSTest | Signal, protocol, validation, persistence, node/device lifecycle, and migration coverage. |

## 3. Solution structure

```text
WagoCloudDeviceSimulator/
├── ClientApp/
│   ├── src/app/
│   │   ├── services/
│   │   │   ├── device-api.service.ts   # Typed REST client for nodes and devices
│   │   │   └── device.models.ts        # UI contracts and defaults
│   │   ├── app.component.*             # Fleet tree, node/device editors, live values
│   │   └── main.ts                     # Standalone Angular bootstrap
│   └── proxy.conf.js                   # Development /api proxy
├── Contracts/
│   ├── NodeDtos.cs                     # Server node upsert and response models including non-secret tenantId
│   └── DeviceDtos.cs                   # Public device API models; no secret or tenant field in DeviceDto
├── Controllers/
│   ├── NodesController.cs              # Server node CRUD endpoints
│   └── DevicesController.cs            # Device and telemetry endpoints
├── Data/
│   ├── SimulatorDbContext.cs           # EF Core node/device and owned-tag mapping
│   ├── SqliteConfigurationStore.cs     # Transactional persistence and legacy import
│   └── Migrations/                     # Versioned SQLite schema
├── Models/
│   ├── ServerNodeDefinition.cs         # Persisted transport and endpoint owner
│   ├── DeviceDefinition.cs             # Persisted/runtime device configuration linked to a node
│   ├── TagDefinition.cs
│   ├── TelemetrySample.cs
│   └── Enums.cs
├── Services/
│   ├── DeviceManager.cs                # Node/device CRUD, lifecycle, initialization
│   ├── DeviceRuntime.cs                # Per-device state machine bound to a node snapshot and retry loop
│   ├── SignalGenerator.cs              # Telemetry algorithms
│   ├── ServerNodeValidator.cs          # Node endpoint and SaaS tenant validation
│   ├── DeviceValidator.cs              # Device validation against its node transport
│   └── ApiExceptionMiddleware.cs       # ProblemDetails mapping
├── Transports/
│   ├── ITelemetryTransport.cs          # Transport extension point
│   ├── WagoCloudTelemetryTransport.cs  # Azure IoT Hub connection and handshake
│   ├── WagoPlcTelemetryTransport.cs    # On-premise and SaaS MQTT connection and handshake
│   ├── WagoProtocolTopics.cs           # Direct MQTT version/topic mapping
│   └── WagoProtocolMessages.cs         # Shared WAGO JSON envelopes
├── tests/WagoCloudDeviceSimulator.Tests/
├── docs/
└── Program.cs                          # Composition root and HTTP pipeline
```

## 4. Core domain model

### 4.1 ServerNodeDefinition

A server node owns the shared network endpoint for all devices under it:

- Local `Id`.
- `Transport`: `wagoCloud`, `wagoPlc`, or `wagoPlcSaas`. It is fixed after creation.
- `Hostname`: IoT Hub hostname for WAGO Cloud, or broker hostname/IP for WAGO PLC and WAGO PLC (SaaS).
- `MqttPort` and `MqttUseTls`: used by WAGO PLC and WAGO PLC (SaaS) nodes; cloud nodes normalize them to `1883` and `false`.
- `TenantId`: required for WAGO PLC (SaaS) nodes, trimmed, at most 128 characters, non-empty, and containing no `/` or NUL (`U+0000`). It is stored empty for other node transports and exposed by the API as a non-secret field.

Node uniqueness includes transport type. WAGO Cloud nodes are unique by transport and case-insensitive hostname. WAGO PLC nodes are unique by transport, case-insensitive hostname, port, and TLS flag. WAGO PLC (SaaS) nodes are unique by transport, case-insensitive hostname, port, TLS flag, and tenant ID (case-insensitively), so the same endpoint with different tenant IDs is allowed. Editing a node endpoint or SaaS tenant stops every affected child runtime and replaces it with a new runtime bound to the updated node snapshot, preserving device definitions, credentials, and tags. Deleting a node removes its child runtimes and cascades to its stored devices. A node may have zero devices.

### 4.2 DeviceDefinition

A device contains:

- Local `Id`, a globally unique display `Name`, and a `NodeId` reference to its server node.
- `CloudDeviceId` identifies the device in WAGO Cloud. WAGO PLC devices use their trimmed `Name` as the WAGO topic segment `{CID}` and top-level JSON `ClientId`. On-premise WAGO PLC devices use their trimmed `Name` as the MQTT username; WAGO PLC (SaaS) devices use `{node.tenantId}/{device name}` with the trimmed device name and the tenant ID from their server node. PLC names cannot contain `/`, `+`, `#`, or NUL (`U+0000`).
- A per-device `ActivationKey`, persisted in SQLite and excluded from API responses.
- An `MqttPassword` for direct MQTT. The password is required for WAGO PLC and WAGO PLC (SaaS), persisted, and excluded from API responses.
- `TelemetryIntervalMs`, `CollectionId`, and `CollectionName`.
- Simulated `OrderNumber` and `FirmwareVersion`.
- A list of 1–50 `TagDefinition` objects.

The node determines the transport, validation rules, endpoint, and SaaS tenant used by the device. Device names are unique across the fleet, while cloud device IDs are unique within their node. Each runtime owns its own credentials and immutable device/node snapshots. Editing a device stops and replaces only that runtime; editing its node endpoint or SaaS tenant stops and recreates all runtimes on that node while preserving device credentials and tags. A blank activation key or MQTT password in an update preserves the current device's saved secret; other devices are unaffected. WAGO PLC and WAGO PLC (SaaS) devices require a password; on-premise nodes use the device name as the MQTT username, while SaaS nodes use `{node.tenantId}/{device name}`. API reads expose the node's `TenantId` and only the `HasActivationKey` and `HasMqttPassword` flags for device credentials.

### 4.3 TagDefinition

Each tag declares its name, engineering unit, WAGO value type, signal kind, numeric range, period, constant numeric value, and constant text value. Server-side validation restricts incompatible combinations, such as non-constant strings and non-toggle/non-constant Booleans.

### 4.4 TelemetrySample

A sample consists of a UTC `DateTimeOffset` and a name-to-value dictionary. Values retain their JSON types: REAL is a number, DWORD is an integer, BOOL is a Boolean, and STRING is text.

## 5. Runtime design

### 5.1 Ownership and isolation

`DeviceManager` owns a `ConcurrentDictionary<Guid, DeviceRuntime>` plus a `ConcurrentDictionary<Guid, ServerNodeDefinition>` of persisted nodes. A runtime owns:

- One immutable device definition and one immutable server node snapshot for its lifetime.
- One signal-generator state instance.
- One active asynchronous run task at most.
- One cancellation source for its current run.
- A bounded queue containing at most 100 successful samples.
- Status, last error, last telemetry timestamp, and message counter.

Device edits stop and replace only that runtime. Node edits stop and replace every runtime bound to the node with the updated node snapshot. This avoids partially applied endpoint, collection, or credential changes. Deleting a node removes its child runtimes and storage rows.

### 5.2 State model

```mermaid
stateDiagram-v2
    [*] --> Stopped
    Stopped --> Connecting: Start
    Connecting --> Running: Connect + handshake + configuration
    Connecting --> Faulted: Connection / negotiation failure
    Running --> Faulted: Publish or connection failure
    Faulted --> Connecting: Backoff elapsed
    Connecting --> Stopped: Stop
    Running --> Stopped: Stop
    Faulted --> Stopped: Stop
    Stopped --> Stopped: Update / Delete
```

`Faulted` is recoverable: the same runtime retries until it succeeds or is stopped. Backoff doubles from two seconds and is capped at 30 seconds. A successful connection resets the retry counter and clears the last error.

### 5.3 Publish loop

1. Create the transport selected by the runtime's node transport.
2. Connect with both the device definition and node snapshot, then, for either WAGO network transport, complete protocol negotiation and initial configuration.
3. Mark the runtime `Running`.
4. Generate a sample immediately.
5. Publish the sample.
6. Record the sample only after successful publication.
7. Delay for the configured interval.
8. Repeat until cancellation or failure.

All waits observe the device cancellation token. Transport failures are isolated to the owning runtime.

## 6. WAGO protocol integration

### 6.1 Connection sequence

```mermaid
sequenceDiagram
    participant R as DeviceRuntime
    participant T as WagoCloudTelemetryTransport
    participant H as Azure IoT Hub
    participant C as WAGO Cloud application

    R->>T: ConnectAsync(definition, node)
    T->>H: MQTT/TLS connection to node endpoint with device key
    T->>C: DeviceHello + MessageType property
    C-->>T: CloudHello(selected version)
    Note over T: 20-second negotiation timeout
    T->>C: DeviceInfo
    T->>C: DeviceState
    T->>C: TagConfiguration
    T-->>R: Connected
    loop Every configured interval
        R->>T: TagValues sample
        T->>C: TagValues + MessageType property
    end
```

### 6.2 Direct MQTT topic mapping

`WagoPlcTelemetryTransport` serves both `wagoPlc` and `wagoPlcSaas`. It uses MQTTnet with MQTT 3.1.1, clean session, a 30-second keepalive, QoS 1, required password authentication, and optional system-trusted TLS. The MQTT username is the device name for on-premise WAGO PLC and `{node.tenantId}/{device name}` (trimmed device name) for WAGO PLC (SaaS). It takes the broker endpoint and tenant ID from the server node snapshot and generates a new random UUID as the MQTT client ID for every connection, including reconnects. The UUID is not editable or persisted. A missing password, or a missing tenant ID on a SaaS node, is rejected before connecting. It subscribes to `{CID}/CloudHello` before publishing `{CID}/DeviceHello`, then applies the same 20-second negotiation timeout as the Azure transport.

| Negotiated version | Data topic pattern | Example |
|---|---|---|
| 1.0 | `{CID}/{MessageType}` | `plc-01/TagValues` |
| 1.2 | `1.2/{CID}/{MessageType}` | `1.2/plc-01/TagValues` |
| 1.4.0 | `1.4/{CID}/{MessageType}` | `1.4/plc-01/TagValues` |
| 1.5.0 | `1.5/{CID}/{MessageType}` | `1.5/plc-01/TagValues` |

`WagoProtocolTopics` centralizes this mapping. Unlike the Azure transport, direct MQTT does not attach a `MessageType` application property; the topic carries the message type. Both transports use `WagoProtocolMessages`, but every outgoing WAGO PLC and WAGO PLC (SaaS) JSON payload, including `DeviceHello`, adds a top-level `ClientId` equal to the trimmed PLC name, not the MQTT connection UUID. The WAGO topic segment `{CID}` remains the trimmed PLC name for both PLC transports, independent of the SaaS tenant-qualified MQTT username. WAGO Cloud payloads are unchanged.

### 6.3 Protocol versions and encoding

The simulator offers uncompressed JSON protocol versions 1.0, 1.2, 1.4.0, and 1.5.0. It uses the version selected by `CloudHello` in subsequent `WagoProtocol` fields. Compressed variants and Sparkplug are outside the current transport contract.

### 6.4 Message responsibilities

| Message | Responsibility |
|---|---|
| `DeviceHello` | Advertise supported protocol versions. |
| `DeviceInfo` | Describe the simulated controller and data agent. |
| `DeviceState` | Report simulated RUN/SYS state at connection time. |
| `TagConfiguration` | Declare the complete collection, sampling behavior, and tag metadata. |
| `TagValues` | Publish timestamped values for the declared collection. |

`TagConfiguration` uses `SamplingControl = iec_only` because cloud-originated interval commands are not implemented. Unknown inbound application messages are ignored; only `CloudHello` is required by the current scope.

## 7. API design

### 7.1 Server node API

Base route: `/api/nodes`

| Method | Route | Purpose |
|---|---|---|
| GET | `/` | List persisted server nodes. |
| GET | `/{id}` | Read one server node. |
| POST | `/` | Create a server node. |
| PUT | `/{id}` | Stop and recreate child runtimes after updating the node endpoint. |
| DELETE | `/{id}` | Delete the node and cascade-delete its child devices and runtimes. |

Node upsert requests contain `transport`, `hostname`, `mqttPort`, and `mqttUseTls`; WAGO PLC (SaaS) node requests also require a non-empty `tenantId` (maximum 128 characters, no `/` or NUL, trimmed), and node responses include `tenantId`. `transport` is `wagoCloud`, `wagoPlc`, or `wagoPlcSaas`. Cloud nodes normalize port/TLS to `1883`/`false`; WAGO PLC and WAGO PLC (SaaS) nodes validate port `1..65535`. Node uniqueness includes transport type, hostname, port, and TLS for MQTT transports, plus tenant ID for WAGO PLC (SaaS) so the same endpoint with different tenants is allowed. Transport cannot change on update; changing a SaaS node's tenant recreates child runtimes while preserving device credentials and tags. Node deletion returns HTTP 204 (404 when missing); child devices are removed because deletion cascades.

### 7.2 Device API

Base route: `/api/devices`

| Method | Route | Purpose |
|---|---|---|
| GET | `/` | List devices and runtime snapshots. |
| GET | `/{id}` | Read one device snapshot. |
| POST | `/` | Create a device under an existing node. |
| PUT | `/{id}` | Stop and replace a device definition. |
| DELETE | `/{id}` | Stop and delete a device. |
| POST | `/{id}/start` | Start one device after validation. |
| POST | `/{id}/stop` | Stop one device. |
| POST | `/start-all` | Request start for every device. |
| POST | `/stop-all` | Stop every device. |
| GET | `/{id}/telemetry?take=25` | Read recent successful samples, newest first. |

Device upsert contracts contain `nodeId` plus per-device settings and credentials. Endpoint fields and the SaaS tenant are inherited from the node and are not part of device upsert or response DTOs. WAGO PLC devices require an MQTT password; on-premise devices use the device name as the MQTT username, while WAGO PLC (SaaS) devices use `{node.tenantId}/{device name}`. Device responses never contain `ActivationKey` or `MqttPassword`; they expose only `HasActivationKey` and `HasMqttPassword`. Device names are globally unique case-insensitively; cloud device IDs are unique within their node.

Enums use camel-case strings in JSON. Validation failures (invalid endpoints, duplicate nodes, unknown node references, duplicate device names/IDs, node transport changes) return HTTP 400; unknown node or device IDs return HTTP 404.

Starting the fleet does not fail as a single transaction when a device lacks required credentials: other devices can still run while the affected device reports its configuration/connection error.

## 8. Frontend architecture

The Angular application uses a standalone root component and a typed `DeviceApiService`. It has two polling flows:

- A combined `forkJoin` of `/api/nodes` and `/api/devices` every two seconds, rendering persisted server nodes (including empty nodes) as a collapsible tree sorted by transport and endpoint, with per-node bulk start/stop actions and Add device/Edit node/Delete node actions.
- Selected-device telemetry every two seconds.

The toolbar provides **Add node** and fleet-wide start/stop; there is no global Add device action. The node editor creates or edits a node endpoint, keeps transport immutable on edit, shows a required tenant ID field for WAGO PLC (SaaS), and explains that saving an edit recreates child runtimes. The device editor is opened from a node, displays the selected node as fixed context, and only exposes device fields (cloud device ID/activation key, or PLC name/MQTT password, collection, tags, interval) with no tenant field. There is no MQTT client ID field. Deleting a node requires confirmation naming the child device count and closes any related editor.

An open editor is a separate local object and is not overwritten by polling. Node and device actions trigger an immediate refresh, while polling eventually reconciles asynchronous `Connecting`, `Running`, and `Faulted` transitions.

The production build is copied into ASP.NET Core's publish output by the template's SPA publish target. During development, the SPA proxy forwards `/api` requests to the backend.

## 9. Persistence and consistency

`SqliteConfigurationStore` uses `IDbContextFactory<SimulatorDbContext>` and stores the database at `App_Data/simulator.db`. EF Core migrations run automatically during initialization.

The schema contains:

- `Nodes` for server-node transport and endpoint settings, including the WAGO PLC (SaaS) tenant ID.
- `Devices` for node reference (`NodeId` with a cascade-delete foreign key), display name, cloud device ID (for WAGO Cloud), and persisted credentials.
- `Tags` as an owned collection with a device foreign key and cascade delete.

Node and device writes are serialized through a semaphore and executed in a transaction. The store deletes existing device rows (with owned-tag cascade) and node rows, inserts current nodes, then inserts devices and their tags, and commits. `Nodes` persist transport, hostname, MQTT port, TLS flag, and `TenantId`; `Devices` persist `NodeId`, `CloudDeviceId`, `ActivationKey`, `MqttPassword`, collection settings, and tags.

The `PerDeviceCloudCredentials` migration added `Devices.Hostname`, copied the former shared hostname onto existing device rows, and dropped the obsolete `Subscriptions` table. `PersistDeviceActivationKeys` adds `Devices.ActivationKey`; existing rows receive an empty key until configured. `AddWagoPlcMqttConfiguration` adds MQTT port, username, password, and TLS columns, assigning port 1883 to existing rows. `RemovePreviewTransport` deletes devices stored with the discontinued preview transport. `AddServerNodes` creates `Nodes`, groups existing devices into distinct node rows (cloud by transport/hostname; PLC by transport/hostname/port/TLS, case-insensitively), adds `Devices.NodeId`, links rows while preserving credentials and tags, drops the old per-device endpoint columns, and creates the cascade-delete foreign key and index. `RemovePlcMqttUsername` drops `Devices.MqttUsername` while preserving device rows, passwords, and tags; WAGO PLC connections use the device name as the MQTT username. `AddWagoPlcSaasTenant` adds `Devices.TenantId` as a non-null `TEXT` column with maximum length 128 and a default of empty, so existing device rows start with an empty tenant until configured for WAGO PLC (SaaS). `MoveWagoPlcSaasTenantToNodes` adds `Nodes.TenantId` as a non-null `TEXT` column with maximum length 128 and a default of empty, copies the non-empty tenant from child devices to WAGO PLC (SaaS) nodes, and drops `Devices.TenantId`.

When the database contains no nodes or devices and legacy `App_Data/devices.json` exists, the store imports compatible network devices once, deduplicates them into matching nodes, preserves each device's activation key or MQTT password and tags, and leaves the file unchanged. Legacy preview entries are skipped, and legacy MQTT usernames are ignored because the device name is now used as the username.

The `App_Data` directory is excluded from source control. Message counters, latest values, status, and history are intentionally not persisted. Node and device definitions and credentials are restored, and devices reload in the stopped state.

## 10. Security architecture

- Each activation key or MQTT password is submitted through its device's upsert API, stored in its `Devices` row, and loaded into that device's runtime at startup. Node endpoints and WAGO PLC (SaaS) tenant IDs are non-secret fields stored in `Nodes`; WAGO PLC MQTT usernames are derived from device names and WAGO PLC (SaaS) usernames from the node's non-secret `TenantId` plus the trimmed device name, rather than stored separately.
- API responses expose only per-device credential presence, never a secret value.
- SQLite round-trip and manager-restart tests verify persistence; DTOs and API smoke tests verify that credentials are not exposed.
- `App_Data/simulator.db` contains credentials and must receive appropriate filesystem protection and backup handling.
- Real cloud communication uses the Azure IoT Hub device SDK with MQTT/TLS. Direct MQTT for WAGO PLC and WAGO PLC (SaaS) can use TCP or TLS with certificates from the host system trust store; custom CA-file import is not implemented.
- The current application does not authenticate UI/API users. Deployment must therefore be limited to a trusted local or private test environment until an authentication layer is added.
- Error messages are shown to the operator but must not be used as a secret-logging channel; credentials must not be inserted into custom error text.

## 11. Concurrency and resource limits

- Fleet dictionary operations are thread-safe.
- Device lifecycle transitions are guarded by a per-runtime semaphore.
- Store writes are guarded by a semaphore; each operation receives an EF Core context from the context factory.
- Each runtime has at most one active run task.
- Telemetry history is bounded at 100 samples per device.
- Signal generation is confined to one runtime loop, so per-device random-walk and counter state does not require cross-thread synchronization.
- The 500 ms minimum interval and 50-tag limit are guardrails, not a certified capacity benchmark.

## 12. Error handling and observability

Transport errors are captured in `DeviceDto.LastError` with the scheduled retry number. The UI presents status badges and error text per device. ASP.NET Core exception middleware converts expected validation and lookup failures into `ProblemDetails` responses.

Current monitoring is UI-oriented. Production-like deployment would additionally require structured connection/publish logs, metrics, health checks, and secret-safe distributed tracing.

## 13. Build, test, and deployment

### Development

1. Restore .NET and npm dependencies.
2. Run the ASP.NET Core project.
3. The SPA integration starts Angular's HTTPS development server and proxies API calls.
4. Open the backend launch URL; it forwards the browser to the Angular UI through the SPA proxy.

### Automated verification

- `dotnet test WagoCloudDeviceSimulator.slnx --configuration Release`
- `npm run build` from `ClientApp`
- `dotnet publish WagoCloudDeviceSimulator.csproj --configuration Release`

The 37-test suite covers signal behavior, shared protocol schemas, direct MQTT topic mapping, node-based transport selection, DWORD typing, domain and node validation, node tenant validation and trimming, multi-device publishing, cloud/MQTT secret retention and required MQTT passwords, on-premise device-name and SaaS `{node.tenantId}/{device name}` usernames, SQLite node/device/tag round-trips including node tenant IDs, manager restart recovery, node endpoint and tenant updates with runtime recreation preserving credentials and tags, cascade node deletion, legacy JSON deduplication into nodes, and the `AddServerNodes`/`RemovePlcMqttUsername`/`AddWagoPlcSaasTenant`/`MoveWagoPlcSaasTenantToNodes` schema migrations. API and browser smoke checks additionally verified node CRUD, per-node device creation, endpoint and tenant update recreation notices, cascade deletion, empty-state handling, required WAGO PLC MQTT passwords with device-name usernames, WAGO PLC (SaaS) node tenant handling and username format, edit-form password retention, and secret non-disclosure. Live WAGO Cloud and production WAGO SCADA contract tests still require customer credentials and infrastructure.

### Deployment topology

The MVP is a single-process, single-node application. It has no shared runtime coordinator and must not be scaled to multiple replicas using the same local SQLite file. A multi-replica version would require a centralized database, distributed device ownership, and externalized secret management.

## 14. Extension points

- Add another transport by implementing `ITelemetryTransport` and extending `TelemetryTransportFactory`.
- Add a new signal by extending `SignalKind`, validation, `SignalGenerator`, and the Angular editor.
- Replace SQLite with another database by changing the EF Core provider or implementing `ISimulatorConfigurationStore`.
- Replace polling with SignalR if sub-second fleet updates become necessary.
- Add durable offline queues inside the runtime without changing protocol message construction.

## 15. Reference material

- [WAGO Cloud quick start](https://www.wago.com/se/download/public/Quick_Start_Guide_WAGO_Cloud_EN_20201005/Quick_start_guide_q2759xxxx__WAGO_Cloud__0en_400_20200213.pdf)
- [WAGO Cloud Connectivity application note](https://www.wago.com/us/download/public/Sparkplug_App/ApplicationNote_Cloud%2BConnectivity_Sparkplug.pdf)
- [WAGO Cloud REST API documentation](https://wagocloudreleasenotes.blob.core.windows.net/rest-api-documentation/WAGO%20Cloud%20-%20REST-API%20Documentation.pdf)
- [WAGO Cloud Connectivity download package, including WAGO Messaging Protocol](https://www.wago.com.cn/cn/d/15719)
- [WAGO SCADA — WAGO Protocol device configuration](https://docs.wagoscada.cn/zh/v52/management-platform/devices/wago-protocol/)
