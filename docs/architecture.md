# WAGO Cloud Device Simulator — Architecture

**Architecture status:** Implemented MVP  
**Primary artifact:** `WagoCloudDeviceSimulator.slnx`

## 1. Architectural overview

The solution is a single-host web application created from the **Angular and ASP.NET Core** project template. Angular provides the device-management and live-monitoring UI. ASP.NET Core owns device definitions, simulation runtimes, protocol serialization, persistence, and cloud connections.

Two transports implement the same boundary:

- **Preview transport:** accepts generated samples without external network traffic. The runtime records them for browser monitoring.
- **WAGO Cloud transport:** negotiates the WAGO protocol and publishes messages through an Azure IoT Hub device client.

```mermaid
flowchart LR
    User[Engineer / Tester] -->|HTTPS| Angular[Angular 22 UI]
    Angular -->|JSON /api/devices + /api/subscription| API[ASP.NET Core Controllers]
    API --> Manager[DeviceManager]
    Manager --> Runtime[Independent DeviceRuntime per device]
    Runtime --> Signals[SignalGenerator]
    Runtime --> Preview[PreviewTelemetryTransport]
    Runtime --> Wago[WagoCloudTelemetryTransport]
    Manager --> Store[SqliteConfigurationStore]
    Store --> EF[SimulatorDbContext]
    EF --> Database[(App_Data/simulator.db)]
    Wago --> Protocol[WagoProtocolMessages]
    Protocol --> IoT[Azure IoT Hub MQTT/TLS]
    IoT --> Cloud[WAGO Cloud]
```

## 2. Technology decisions

| Decision | Choice | Rationale |
|---|---|---|
| Backend | ASP.NET Core 10 | Current .NET LTS baseline, dependency injection, hosted services, cancellation, and JSON APIs. |
| Frontend | Angular 22 standalone application | Matches the requested template and provides typed forms, HTTP services, and reactive polling. |
| Cloud client | `Microsoft.Azure.Devices.Client` 1.43 | Handles Azure IoT Hub device authentication, MQTT transport, message properties, and C2D receive flow. |
| Real-time UI | Two-second HTTP polling | Adequate for MVP scale and avoids an additional WebSocket channel. |
| Persistence | EF Core 10 + SQLite | Relational device/tag storage, transactional writes, migrations, and a small single-file database. |
| Secret storage | Process memory only | Prevents accidental activation-key disclosure through files or API reads. |
| Runtime model | One asynchronous loop per device | Natural lifecycle isolation and independent retry/cancellation. |
| Testing | MSTest | Signal, protocol, validation, persistence, and multi-device integration coverage. |

## 3. Solution structure

```text
WagoCloudDeviceSimulator/
├── ClientApp/
│   ├── src/app/
│   │   ├── services/
│   │   │   ├── device-api.service.ts   # Typed REST client
│   │   │   └── device.models.ts        # UI contracts and defaults
│   │   ├── app.component.*             # Fleet, editor, live values, history
│   │   └── main.ts                     # Standalone Angular bootstrap
│   └── proxy.conf.js                   # Development /api proxy
├── Contracts/
│   ├── DeviceDtos.cs                   # Public API models; no secret field in DeviceDto
│   └── SubscriptionDtos.cs             # Shared hostname and credential-presence contracts
├── Controllers/
│   ├── DevicesController.cs            # Device and telemetry endpoints
│   └── SubscriptionController.cs       # Shared subscription endpoints
├── Data/
│   ├── SimulatorDbContext.cs           # EF Core entity and owned-tag mapping
│   ├── SqliteConfigurationStore.cs     # Transactional persistence and legacy import
│   └── Migrations/                     # Versioned SQLite schema
├── Models/
│   ├── DeviceDefinition.cs             # Persisted/runtime device configuration
│   ├── TagDefinition.cs
│   ├── TelemetrySample.cs
│   └── Enums.cs
├── Services/
│   ├── DeviceManager.cs                # Fleet CRUD, lifecycle, initialization
│   ├── DeviceRuntime.cs                # Per-device state machine and retry loop
│   ├── SignalGenerator.cs              # Telemetry algorithms
│   ├── DeviceValidator.cs              # Domain validation
│   └── ApiExceptionMiddleware.cs       # ProblemDetails mapping
├── Transports/
│   ├── ITelemetryTransport.cs          # Transport extension point
│   ├── PreviewTelemetryTransport.cs
│   ├── WagoCloudTelemetryTransport.cs  # MQTT connection and handshake
│   └── WagoProtocolMessages.cs         # WAGO JSON envelopes
├── tests/WagoCloudDeviceSimulator.Tests/
├── docs/
└── Program.cs                          # Composition root and HTTP pipeline
```

## 4. Core domain model

### 4.1 DeviceDefinition

A device contains:

- Local `Id` and unique display `Name`.
- `Transport`: `preview` or `wagoCloud`.
- A unique `CloudDeviceId` for WAGO Cloud devices.
- Runtime-resolved shared `Hostname` and memory-only `ActivationKey`; neither is stored in the `Devices` table.
- `TelemetryIntervalMs`, `CollectionId`, and `CollectionName`.
- Simulated `OrderNumber` and `FirmwareVersion`.
- A list of 1–50 `TagDefinition` objects.

`DeviceManager` applies the shared subscription values to each runtime definition. API reads expose only `HasActivationKey`; the key is never serialized.

### 4.2 SubscriptionSettings

A singleton row with ID 1 stores the shared IoT Hub hostname in the `Subscriptions` table. The shared activation key is held by `DeviceManager` only in process memory. Updating the hostname or key stops all cloud runtimes before applying the new values. A blank key in an update preserves the existing in-memory key.

### 4.3 TagDefinition

Each tag declares its name, engineering unit, WAGO value type, signal kind, numeric range, period, constant numeric value, and constant text value. Server-side validation restricts incompatible combinations, such as non-constant strings and non-toggle/non-constant Booleans.

### 4.4 TelemetrySample

A sample consists of a UTC `DateTimeOffset` and a name-to-value dictionary. Values retain their JSON types: REAL is a number, DWORD is an integer, BOOL is a Boolean, and STRING is text.

## 5. Runtime design

### 5.1 Ownership and isolation

`DeviceManager` owns a `ConcurrentDictionary<Guid, DeviceRuntime>`. A runtime owns:

- One immutable definition for its lifetime.
- One signal-generator state instance.
- One active asynchronous run task at most.
- One cancellation source for its current run.
- A bounded queue containing at most 100 successful samples.
- Status, last error, last telemetry timestamp, and message counter.

Device edits stop and replace the runtime rather than mutating a running definition. This avoids partially applied collection or credential changes.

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

1. Create the transport selected by the definition.
2. Connect and, for WAGO Cloud, complete protocol initialization.
3. Mark the runtime `Running`.
4. Generate a sample immediately.
5. Publish the sample.
6. Record the sample only after successful publication.
7. Delay for the configured interval.
8. Repeat until cancellation or failure.

All waits observe the device cancellation token. Preview and cloud failures are isolated to the owning runtime.

## 6. WAGO protocol integration

### 6.1 Connection sequence

```mermaid
sequenceDiagram
    participant R as DeviceRuntime
    participant T as WagoCloudTelemetryTransport
    participant H as Azure IoT Hub
    participant C as WAGO Cloud application

    R->>T: ConnectAsync(definition)
    T->>H: MQTT/TLS connection with device key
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

### 6.2 Protocol versions and encoding

The simulator offers uncompressed JSON protocol versions 1.0, 1.2, 1.4.0, and 1.5.0. It uses the version selected by `CloudHello` in subsequent `WagoProtocol` fields. Compressed variants and Sparkplug are outside the current transport contract.

### 6.3 Message responsibilities

| Message | Responsibility |
|---|---|
| `DeviceHello` | Advertise supported protocol versions. |
| `DeviceInfo` | Describe the simulated controller and data agent. |
| `DeviceState` | Report simulated RUN/SYS state at connection time. |
| `TagConfiguration` | Declare the complete collection, sampling behavior, and tag metadata. |
| `TagValues` | Publish timestamped values for the declared collection. |

`TagConfiguration` uses `SamplingControl = iec_only` because cloud-originated interval commands are not implemented. Unknown inbound application messages are ignored; only `CloudHello` is required by the current scope.

## 7. API design

Base route: `/api/devices`

| Method | Route | Purpose |
|---|---|---|
| GET | `/` | List devices and runtime snapshots. |
| GET | `/{id}` | Read one device snapshot. |
| POST | `/` | Create a device. |
| PUT | `/{id}` | Stop and replace a device definition. |
| DELETE | `/{id}` | Stop and delete a device. |
| POST | `/{id}/start` | Start one device after validation. |
| POST | `/{id}/stop` | Stop one device. |
| POST | `/start-all` | Request start for every device. |
| POST | `/stop-all` | Stop every device. |
| GET | `/{id}/telemetry?take=25` | Read recent successful samples, newest first. |

Shared subscription route: `/api/subscription`

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/subscription` | Read the shared hostname and credential-presence flag. |
| PUT | `/api/subscription` | Update shared settings and stop all cloud devices. |

Device upsert contracts contain only the per-device cloud ID. Subscription and device responses never contain `ActivationKey`.

Enums use camel-case strings in JSON. Validation failures return HTTP 400; unknown IDs return HTTP 404.

Starting the fleet does not fail as a single transaction when a cloud device lacks a key: other devices can still run while the affected device reports its configuration/connection error.

## 8. Frontend architecture

The Angular application uses a standalone root component and a typed `DeviceApiService`. It has two polling flows:

- Fleet list every two seconds.
- Selected-device telemetry every two seconds.

An open editor is a separate local object and is not overwritten by polling. Device actions trigger an immediate refresh, while polling eventually reconciles asynchronous `Connecting`, `Running`, and `Faulted` transitions.

The production build is copied into ASP.NET Core's publish output by the template's SPA publish target. During development, the SPA proxy forwards `/api` requests to the backend.

## 9. Persistence and consistency

`SqliteConfigurationStore` uses `IDbContextFactory<SimulatorDbContext>` and stores the database at `App_Data/simulator.db`. EF Core migrations run automatically during initialization.

The schema contains:

- `Devices` for device configuration and per-device cloud IDs.
- `Tags` as an owned collection with a device foreign key and cascade delete.
- `Subscriptions` for the singleton shared hostname.

Device saves are serialized through a semaphore and executed in a transaction: existing device rows are deleted with owned-tag cascade, current definitions and tags are inserted, and the transaction is committed. The shared hostname is updated independently in its own row. `DeviceDefinition.Hostname` and `ActivationKey` are explicitly ignored by EF mapping.

When the database has no devices and legacy `App_Data/devices.json` exists, the store imports that file once and leaves it unchanged. A legacy hostname can initialize the shared subscription row.

The `App_Data` directory is excluded from source control. Message counters, latest values, status, history, and activation keys are intentionally not persisted. Devices reload in the stopped state.

## 10. Security architecture

- The shared activation key is submitted through the subscription API and held only in `DeviceManager` process memory.
- API responses expose only credential presence, never the key.
- EF Core explicitly ignores the runtime key and per-device hostname, and schema/round-trip tests verify secret exclusion.
- Real cloud communication uses the Azure IoT Hub device SDK with MQTT/TLS.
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

The test suite covers signal behavior, protocol schemas, DWORD typing, domain validation, multi-device publishing, shared-subscription application, SQLite round-trips, legacy JSON import, and secret exclusion from persistence. A live WAGO Cloud contract test requires valid credentials and is intentionally not part of the credential-free test suite.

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
