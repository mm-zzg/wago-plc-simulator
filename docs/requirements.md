# WAGO Cloud Device Simulator — Requirements

**Document status:** Implemented MVP  
**Application:** WagoCloudDeviceSimulator  
**Technology baseline:** Angular 22, ASP.NET Core 10

## 1. Purpose

The application is a development and integration-testing tool that simulates multiple independent WAGO controllers. It allows an engineer to define devices, collections, and tags; generate deterministic or varying telemetry; inspect the data locally; and publish the data either to WAGO Cloud through Azure IoT Hub or to an on-premise MQTT broker using the **WAGO Protocol**. Both network transports share the same JSON message bodies.

The simulator is intended for non-production testing. It is not a PLC runtime, a safety controller, or a replacement for hardware-in-the-loop validation.

## 2. Goals

- Run many simulated devices in one application without coupling their lifecycles.
- Group devices in a collapsible tree by server node (IoT Hub or MQTT broker) so devices sharing an endpoint are easy to locate.
- Support WAGO Cloud device registration credentials supplied through the UI.
- Support on-premise WAGO PLC broker host, port, client ID, optional username/password, and TLS settings per device.
- Declare a collection and its tags before sending periodic tag values.
- Make device state, failures, current values, and recent telemetry visible.
- Persist cloud activation keys and MQTT passwords per device while excluding them from API responses and logs.
- Preserve device definitions across application restarts.

## 3. Users and primary workflows

### 3.1 Integration engineer

1. Registers one device per simulated controller in WAGO Cloud.
2. Opens each simulated device's editor and enters its IoT Hub hostname, cloud device ID, and activation key.
3. Configures collections, tags, signal behavior, and publish intervals.
4. Starts one or all simulators and verifies incoming cloud data.

### 3.2 UI or backend developer

1. Configures WAGO Cloud or WAGO PLC devices and observes them in a tree grouped by server node.
2. Starts multiple devices and edits tags while inspecting current and historical samples in the browser.
3. Uses the REST API to automate device lifecycle operations.

### 3.3 Tester

1. Configures boundary values and different signal types.
2. Stops and restarts individual devices while other devices continue publishing.
3. Uses invalid cloud settings to verify visible failure reporting and retry behavior.

## 4. Scope

### 4.1 Implemented scope

- WAGO Cloud transport using device symmetric-key authentication.
- WAGO PLC transport to an on-premise MQTT broker using MQTT 3.1.1, optional username/password authentication, configurable port, and optional TLS.
- Uncompressed WAGO Protocol negotiation for versions 1.0, 1.2, 1.4.0, and 1.5.0, with shared JSON bodies for both network transports.
- `DeviceHello`, `DeviceInfo`, `DeviceState`, `TagConfiguration`, and `TagValues` messages.
- One collection per simulated device with 1–50 tags.
- REAL, DWORD, BOOL, and STRING tags.
- Sine, random-walk, counter, constant, and toggle signal generators.
- Individual, per-server, and fleet-wide start/stop operations.
- Collapsible fleet tree grouped by server node (transport, endpoint, and TLS/TCP mode).
- In-memory recent telemetry, capped at 100 samples per device.
- EF Core SQLite persistence of devices, tags, per-device IoT Hub hostnames, and MQTT broker settings.
- Per-device cloud and MQTT connection fields in the device editor; activation keys and MQTT passwords persist in SQLite.
- One-time import of legacy `App_Data/devices.json` definitions into an empty database.

### 4.2 Explicit non-goals for this version

- Executing PLC logic, IEC 61131 programs, fieldbus protocols, or physical I/O.
- Firmware updates, remote access mediation, and custom cloud-to-device commands.
- Cloud-driven sampling/publishing changes. Collections declare `SamplingControl = iec_only`.
- Offline telemetry buffering or backfill after a network interruption.
- Multiple collections per device.
- GZIP-compressed protocol variants, Sparkplug, x.509 authentication, Azure DPS, custom MQTT CA files, or MQTT WebSocket connections.
- Multi-user authentication, authorization, and multi-tenancy.
- Long-term telemetry storage or production-grade fleet management.

## 5. Functional requirements

### 5.1 Device configuration

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-01 | The system shall create, read, update, and delete simulated devices. | REST endpoints and device editor are available. |
| FR-02 | Each device shall have a locally unique name and a stable local GUID. | Duplicate names are rejected; IDs survive restart. |
| FR-03 | A device shall use `wagoCloud` or `wagoPlc` transport. | Editor exposes both options. |
| FR-04 | Each WAGO Cloud device shall store its IoT Hub hostname and cloud device ID and accept its activation key in the device editor. | Per-device connection fields are available; hostname and ID persist in SQLite. |
| FR-05 | Duplicate hostname and cloud-device-ID combinations shall be rejected. | The same cloud device ID may be used on different IoT Hub hostnames, but not twice on one hostname. |
| FR-06 | Updating a device shall stop its current runtime before replacing its definition. | Updated devices return in the stopped state. |
| FR-07 | Non-secret definitions shall survive an application restart. | EF Core persists devices, hostnames, and owned tags in `App_Data/simulator.db`. |
| FR-08 | Each WAGO Cloud device shall have an independent activation key persisted in SQLite. | API responses expose only each device's `hasActivationKey` flag; restart tests verify key recovery. |
| FR-09 | A blank activation key during device update shall preserve only that device's current saved key. | Per-device manager tests verify key retention and independent hostnames. |
| FR-09A | Each WAGO PLC device shall configure broker hostname/IP, port, topic-safe client ID, optional username/password, and TLS. | Editor and validation enforce the settings; duplicate broker/port/client-ID combinations are rejected. |
| FR-09B | MQTT passwords shall persist in SQLite without API disclosure; blank edits preserve the password and clearing the username selects anonymous access. | Manager and SQLite round-trip tests verify the behavior. |

### 5.2 Collection and tag configuration

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-10 | Each device shall define a collection ID, collection name, and publish interval. | Values appear in `TagConfiguration`. |
| FR-11 | Collection IDs shall be integers from 0 through 255. | Out-of-range input returns HTTP 400. |
| FR-12 | Publish intervals shall be from 500 through 300000 ms. | Out-of-range input returns HTTP 400. |
| FR-13 | Tag names shall be unique per device, start with a letter or underscore, and contain only letters, digits, and underscores. | Invalid or duplicate names return HTTP 400. |
| FR-14 | A device shall contain between 1 and 50 tags. | Editor can add/remove tags; server validates the count. |
| FR-15 | Tag data types shall map to WAGO `real`, `dword`, `bool`, or `string`. | Protocol unit tests verify mapping. |
| FR-16 | Numeric ranges shall be finite, and minimum shall be less than maximum. | Invalid ranges return HTTP 400. |
| FR-17 | DWORD ranges shall remain between 0 and 4294967295. | Invalid ranges return HTTP 400. |

### 5.3 Simulation runtime

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-20 | Each device shall have an independent start/stop lifecycle. | One device can be stopped without stopping its peers. |
| FR-21 | The system shall support start-all and stop-all operations. | Toolbar and fleet API endpoints are provided. |
| FR-22 | A running device shall publish immediately and then wait for its configured interval. | First sample is not delayed by a full interval. |
| FR-23 | Sine signals shall remain within their configured range and use the configured period. | Unit test verifies midpoint and quarter-period maximum. |
| FR-24 | Random-walk values shall be clamped to the configured range. | Unit test exercises 100 samples. |
| FR-25 | Counter values shall increment and wrap to minimum after reaching maximum. | Unit test verifies wrap behavior and integer type. |
| FR-26 | Toggle signals shall alternate at the configured period. | Boolean unit test verifies both transitions. |
| FR-27 | Constant signals shall retain their configured numeric, Boolean, or text value. | Generator handles all declared data types. |
| FR-28 | A transport failure shall mark only the affected device as faulted. | Other runtimes remain independent. |
| FR-29 | A faulted runtime shall retry with exponential backoff capped at 30 seconds. | Last error includes the scheduled retry count. |
| FR-30 | Stopping a device shall cancel connection waits, publish waits, and retry delays. | Lifecycle uses cooperative cancellation. |

### 5.4 WAGO Cloud behavior

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-40 | The transport shall connect to the configured IoT Hub with MQTT and device symmetric-key authentication. | Azure device SDK uses `TransportType.Mqtt`. |
| FR-41 | The transport shall offer supported uncompressed WAGO protocol versions in `DeviceHello`. | Versions 1.0, 1.2, 1.4.0, and 1.5.0 are offered. |
| FR-42 | The transport shall wait up to 20 seconds for `CloudHello`. | Missing/unsupported negotiation produces a visible error. |
| FR-43 | The transport shall send device information, device state, and complete tag configuration before telemetry. | Connection sequence is implemented in the cloud transport. |
| FR-44 | Every outbound message shall carry the WAGO `MessageType` application property. | Shared send method sets the property. |
| FR-45 | Each telemetry message shall contain an ISO 8601 timestamp and a tag-value dictionary. | Protocol unit test verifies the envelope. |
| FR-46 | No activation key shall be accepted from a remote cloud message or exposed to the browser after submission. | API DTO contains only `hasActivationKey`. |

### 5.5 WAGO PLC / on-premise MQTT behavior

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-47 | The transport shall connect to the configured broker using MQTT 3.1.1, clean session, optional credentials, and optional system-trusted TLS. | MQTTnet connection options implement these settings. |
| FR-48 | The transport shall publish `DeviceHello` to `{CID}/DeviceHello`, subscribe to `{CID}/CloudHello`, and wait up to 20 seconds for version negotiation. | A local broker integration check completed negotiation with version 1.2. |
| FR-49 | Direct MQTT topics shall identify message types without Azure application properties. | Version 1.0 uses `{CID}/{MessageType}`; later versions use `{major.minor}/{CID}/{MessageType}`. Topic tests cover all offered versions. |
| FR-49A | The transport shall reuse the WAGO Cloud JSON bodies and send device information, state, and tag configuration before periodic tag values. | Broker capture verified all message types and `WagoProtocol = 1.2`. |
| FR-49B | Direct MQTT publish and subscribe operations shall use QoS 1. | MQTT transport and subscription builders specify at-least-once delivery. |

### 5.6 Monitoring and API

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-50 | The UI shall display configured, running, and faulted device counts and total sent messages. | Summary cards refresh every two seconds. |
| FR-51 | The UI shall display each device's transport, interval, status, and last error. | Device cards contain live state. |
| FR-51A | The UI shall display a collapsible tree of server nodes, one per transport and endpoint (IoT Hub hostname, or broker hostname:port with TCP/TLS mode). | Fleet list renders one collapsible server node per transport, endpoint, and security mode. |
| FR-51B | Each server node shall provide Start and Stop bulk actions for its child devices in addition to the global Start all and Stop all actions. | Server node header actions start or stop every device under that node. |
| FR-52 | The UI shall display latest values for all tags of the selected device. | Current-value cards use the latest successful sample. |
| FR-53 | The UI shall display up to 12 recent samples, newest first. | Selected-device telemetry panel refreshes periodically. |
| FR-54 | The server shall retain at most 100 recent samples per device. | Bounded concurrent queue prevents unbounded growth. |
| FR-55 | Validation errors shall return HTTP 400 with a readable `ProblemDetails` response. | API exception middleware handles validation errors. |
| FR-56 | Requests for missing devices shall return HTTP 404. | API exception middleware handles missing IDs. |

## 6. Non-functional requirements

| ID | Category | Requirement |
|---|---|---|
| NFR-01 | Usability | A new user shall see a clear empty state with an Add device action when no devices are configured. |
| NFR-02 | Responsiveness | The management UI shall refresh fleet state every two seconds without resetting an open editor. |
| NFR-03 | Resource safety | Recent telemetry shall be bounded, and every device shall have only one active runtime loop. |
| NFR-04 | Security | Activation keys and MQTT passwords shall be persisted per device in SQLite, excluded from API responses and logs, and protected as sensitive database content. |
| NFR-05 | Transport security | WAGO Cloud traffic shall use Azure MQTT/TLS on outbound port 8883. WAGO PLC traffic shall support configurable TCP or system-trusted TLS broker ports. |
| NFR-06 | Reliability | Configuration writes shall use SQLite transactions and EF Core migrations. |
| NFR-07 | Maintainability | Protocol formatting, signal generation, persistence, runtime, transport, API, and UI concerns shall be separated. |
| NFR-08 | Testability | Signal generation, protocol envelopes, validation, persistence, and multi-device execution shall have automated tests. |
| NFR-09 | Portability | Backend and frontend shall build on supported Windows, Linux, or macOS development environments. |
| NFR-10 | Performance | The MVP targets tens of devices with intervals of at least 500 ms; large-scale load claims require a separate benchmark. |

## 7. Security and operational constraints

- The application has no built-in user authentication in this version. Run it on a trusted development workstation or private test network, not on a public interface.
- Activation keys and MQTT passwords persist across application restarts. The SQLite database is credential-bearing and must be protected with filesystem permissions and appropriate backup controls.
- The SQLite database contains device names, cloud device IDs/MQTT client IDs, per-device hostnames, usernames, and credentials and is excluded from source control.
- Cloud tests require valid WAGO Cloud device registrations, correct system time, and outbound MQTT/TLS access. WAGO PLC tests require a reachable on-premise broker and a WAGO Protocol-compatible cloud application.
- MQTT TLS uses the host system trust store; a custom CA-file workflow is not included in this version.
- Automatically retrying an invalid credential does not correct it; update the affected device's configuration.

## 8. MVP acceptance checklist

- [x] Project created from the Angular and ASP.NET Core template.
- [x] Devices grouped in a collapsible tree under server nodes by transport, endpoint, and transport security.
- [x] Multiple devices publish independently.
- [x] Device and tag editor with server-side validation.
- [x] Individual, per-server, and fleet-wide lifecycle controls.
- [x] Live current values and bounded recent telemetry.
- [x] WAGO protocol negotiation, configuration, and telemetry messages.
- [x] EF Core SQLite persistence with migration and legacy JSON import.
- [x] Per-device hostname, cloud device ID, and activation-key configuration.
- [x] Per-device activation keys persisted in SQLite without API disclosure.
- [x] WAGO PLC on-premise MQTT transport with shared WAGO Protocol bodies and versioned topics.
- [x] Per-device MQTT settings and passwords persisted in SQLite without API disclosure.
- [x] Requirements and architecture documentation.
- [x] Backend unit/integration tests and Angular production build.

## 9. Recommended next increments

1. Add offline queues and reconnect backfill with configurable limits.
2. Support multiple collections and cloud-driven interval commands.
3. Add scenario playback, CSV import/export, and deterministic random seeds.
4. Add authenticated users and role-based access before shared deployment.
5. Add live WAGO Cloud and WAGO SCADA contract-test environments and publish compatibility results per release.
