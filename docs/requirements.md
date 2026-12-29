# WAGO Cloud Device Simulator — Requirements

**Document status:** Implemented MVP  
**Application:** WagoCloudDeviceSimulator  
**Technology baseline:** Angular 22, ASP.NET Core 10

## 1. Purpose

The application is a development and integration-testing tool that simulates multiple independent WAGO controllers. It allows an engineer to define devices, collections, and tags; generate deterministic or varying telemetry; inspect the data locally; and publish the data either to WAGO Cloud through Azure IoT Hub or to an on-premise or SaaS MQTT broker using the **WAGO Protocol**. Only PLC payloads add a top-level `ClientId`; WAGO Cloud behavior is unchanged.

The simulator is intended for non-production testing. It is not a PLC runtime, a safety controller, or a replacement for hardware-in-the-loop validation.

## 2. Goals

- Run many simulated devices in one application without coupling their lifecycles.
- Model server nodes as persisted entities that own the transport and endpoint, and organize devices in a collapsible tree under their node.
- Support WAGO Cloud device registration credentials supplied through the UI.
- Support on-premise WAGO PLC broker host, port, and TLS settings per server node, with a required MQTT password per device and the trimmed PLC name as the MQTT username.
- Support WAGO PLC (SaaS) broker host, port, TLS settings, and required tenant ID per server node, with `{node.tenantId}/{device name}` as the MQTT username and a required MQTT password per device.
- Declare a collection and its tags before sending periodic tag values.
- Make device state, failures, current values, and recent telemetry visible.
- Persist server endpoints on nodes and activation keys/MQTT passwords per device while excluding secrets from API responses and logs.
- Preserve node and device definitions across application restarts.

## 3. Users and primary workflows

### 3.1 Integration engineer

1. Registers one device per simulated controller in WAGO Cloud.
2. Creates an IoT Hub server node with the IoT Hub hostname, or reuses an existing node.
3. Uses **Add device** inside that node and enters the device's cloud device ID and activation key.
4. Configures collections, tags, signal behavior, and publish intervals.
5. Starts one or more simulators and verifies incoming cloud data.

### 3.2 UI or backend developer

1. Creates WAGO Cloud, WAGO PLC, or WAGO PLC (SaaS) server nodes, adds devices inside them, and observes the collapsible tree.
2. Starts multiple devices and edits node endpoints, devices, or tags while inspecting current and historical samples in the browser.
3. Uses the REST API to automate node and device lifecycle operations.

### 3.3 Tester

1. Configures boundary values, different signal types, and multiple server nodes.
2. Stops and restarts individual devices, a node's devices, or the fleet while other devices continue publishing.
3. Uses invalid node endpoints or device credentials to verify visible failure reporting and retry behavior.

## 4. Scope

### 4.1 Implemented scope

- WAGO Cloud transport using device symmetric-key authentication.
- WAGO PLC transport to an on-premise MQTT broker using MQTT 3.1.1; broker host, port, and TLS are owned by the server node, while each connection uses a new random UUID as its MQTT client ID.
- WAGO PLC (SaaS) transport to a SaaS MQTT broker using MQTT 3.1.1; broker host, port, TLS, and the required tenant ID are owned by the server node, each device requires an MQTT password, the MQTT username is `{node.tenantId}/{device name}`, and each connection uses a new random UUID as its MQTT client ID.
- Persisted server nodes with CRUD operations, endpoint editing, and cascade deletion of child devices.
- Uncompressed WAGO Protocol negotiation for versions 1.0, 1.2, 1.4.0, and 1.5.0 on both network transports.
- `DeviceHello`, `DeviceInfo`, `DeviceState`, `TagConfiguration`, and `TagValues` messages.
- One collection per simulated device with 1–50 tags.
- REAL, DWORD, BOOL, and STRING tags.
- Sine, random-walk, counter, constant, and toggle signal generators.
- Individual, per-server-node, and fleet-wide start/stop operations.
- Collapsible fleet tree built from persisted server nodes (including empty nodes), showing endpoint and TCP/TLS mode.
- In-memory recent telemetry, capped at 100 samples per device.
- EF Core SQLite persistence of server nodes, devices, tags, node endpoints, and per-device settings.
- Node and device editors for node endpoints (including the WAGO PLC (SaaS) tenant ID) and per-device cloud device ID/activation key or PLC name/MQTT password; the device name is the WAGO PLC MQTT username, the node tenant ID and device name form the SaaS MQTT username, and secrets persist in SQLite.
- One-time import of legacy `App_Data/devices.json` definitions into an empty database, deduplicated into matching server nodes.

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
| FR-01 | The system shall create, read, update, and delete simulated devices inside server nodes. | REST endpoints and the per-node device editor are available. |
| FR-02 | Each device shall have a locally unique name and a stable local GUID. | Duplicate names are rejected case-insensitively; IDs survive restart. |
| FR-03 | Each device shall belong to a server node and inherit its `wagoCloud`, `wagoPlc`, or `wagoPlcSaas` transport and endpoint. | Device requests require `nodeId`; the device editor shows a fixed node context and no endpoint fields. |
| FR-03A | The system shall create, read, update, and delete persisted server nodes with transport, hostname, and PLC port/TLS settings for WAGO PLC and WAGO PLC (SaaS), plus a required tenant ID for WAGO PLC (SaaS). | `/api/nodes` endpoints and Add node/Edit node/Delete node UI actions are available; node upsert and response DTOs include `tenantId`. |
| FR-03B | Server node uniqueness shall include transport type, rejecting duplicate cloud hostnames case-insensitively, duplicate MQTT hostname/port/TLS combinations case-insensitively within each transport, and duplicate WAGO PLC (SaaS) tenant IDs on the same hostname/port/TLS. | Duplicate node creation returns HTTP 400; cloud nodes ignore port/TLS; WAGO PLC and WAGO PLC (SaaS) nodes distinguish transport type and TLS from TCP; the same SaaS endpoint with different tenant IDs is allowed. |
| FR-03C | A server node's transport shall be immutable; updating its endpoint or, for WAGO PLC (SaaS), its tenant ID shall stop and recreate every affected child runtime while preserving device definitions, credentials, and tags. | Manager tests verify runtime recreation, preserved credentials/tags, tenant-triggered recreation, and rejected transport changes; the UI reports the recreation. |
| FR-03D | Deleting a server node shall remove its child devices and runtimes. | Deleting a node cascades to child devices in persistence and API behavior; the UI requires confirmation that names the child count. |
| FR-04 | Each WAGO Cloud device shall store its cloud device ID and accept its activation key in the device editor; the IoT Hub hostname comes from its node. | Device fields are available; cloud ID and key persist in SQLite. |
| FR-05 | Duplicate cloud device IDs shall be rejected within the same server node. | The same cloud device ID may be used on different nodes, but not twice on one node. |
| FR-06 | Updating a device shall stop its current runtime before replacing its definition. | Updated devices return in the stopped state. |
| FR-07 | Non-secret node and device definitions shall survive an application restart. | EF Core persists nodes, devices, and owned tags in `App_Data/simulator.db`. |
| FR-08 | Each WAGO Cloud device shall have an independent activation key persisted in SQLite. | API responses expose only each device's `hasActivationKey` flag; restart tests verify key recovery. |
| FR-09 | A blank activation key during device update shall preserve that device's current saved key. | Manager tests verify key retention across devices on shared nodes. |
| FR-09A | For on-premise WAGO PLC, the trimmed PLC name shall serve as the MQTT username; for WAGO PLC (SaaS), the MQTT username shall be `{node.tenantId}/{device name}` using the tenant ID from the server node and the trimmed device name. For both PLC transports, the trimmed PLC name shall remain the WAGO topic segment `{CID}` and top-level JSON `ClientId`, and the MQTT connection client ID shall be a new random UUID per connection. | Reject PLC names containing `/`, `+`, `#`, or NUL (`U+0000`). The editor offers no MQTT client ID or device tenant field. Tests verify both username formats, unchanged `{CID}`/`ClientId` payloads, and random connection UUIDs. |
| FR-09B | MQTT passwords shall be required for WAGO PLC and WAGO PLC (SaaS), persist in SQLite without API disclosure, and be preserved across blank updates when already saved. | Manager and SQLite round-trip tests verify required-password validation, retention, and non-disclosure. |
| FR-09C | WAGO PLC (SaaS) server nodes shall have a required tenant ID of at most 128 characters that cannot contain `/` or NUL (`U+0000`); the trimmed value persists on the node and is exposed by the node API as non-secret `tenantId`, while other node transports store an empty value and device DTOs do not include `tenantId`. | Node validation, manager update, SQLite round-trip, API DTO, and migration tests verify tenant requirements, trimming, node persistence, non-secret node exposure, and exclusion from device contracts. |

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

### 5.5 WAGO PLC / MQTT behavior (on-premise and SaaS)

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-47 | The transport shall connect to the configured broker using MQTT 3.1.1, clean session, required password credentials, a transport-specific username (device name for on-premise WAGO PLC, `{node.tenantId}/{device name}` for WAGO PLC (SaaS)), a new random UUID client ID per connection, and optional system-trusted TLS. | MQTTnet connection options implement these settings; tests verify both username formats and connection client IDs. |
| FR-48 | The transport shall publish `DeviceHello` to `{CID}/DeviceHello`, subscribe to `{CID}/CloudHello`, and wait up to 20 seconds for version negotiation. | A local broker integration check completed negotiation with version 1.2. |
| FR-49 | Direct MQTT topics shall identify message types without Azure application properties. | Version 1.0 uses `{CID}/{MessageType}`; later versions use `{major.minor}/{CID}/{MessageType}`. Topic tests cover all offered versions. |
| FR-49A | The transport shall send device information, state, and tag configuration before periodic tag values. | Every outgoing WAGO PLC and WAGO PLC (SaaS) JSON payload, including `DeviceHello`, contains the trimmed PLC name as top-level `ClientId` and topic segment `{CID}`, never the connection UUID. |
| FR-49B | Direct MQTT publish and subscribe operations shall use QoS 1. | MQTT transport and subscription builders specify at-least-once delivery. |

### 5.6 Monitoring and API

| ID | Requirement | Acceptance evidence |
|---|---|---|
| FR-50 | The UI shall display configured, running, and faulted device counts and total sent messages. | Summary cards refresh every two seconds. |
| FR-51 | The UI shall display each device's node endpoint, interval, status, and last error. | Device cards and detail facts contain live state and the endpoint inherited from the node. |
| FR-51A | The UI shall display a collapsible tree of persisted server nodes from `/api/nodes`, including nodes with no child devices. | Fleet list renders one collapsible server node per persisted node with endpoint and TCP/TLS labels. |
| FR-51B | Each server node shall provide Start and Stop bulk actions for its child devices in addition to the global Start all and Stop all actions. | Server node header actions start or stop every device under that node and are disabled for empty nodes. |
| FR-51C | Each server node shall provide Add device, Edit node, and Delete node actions; devices are created only from within a node. | Node toolbar exposes the actions; the toolbar has no global Add device button; empty state offers Add node. |
| FR-52 | The UI shall display latest values for all tags of the selected device. | Current-value cards use the latest successful sample. |
| FR-53 | The UI shall display up to 12 recent samples, newest first. | Selected-device telemetry panel refreshes periodically. |
| FR-54 | The server shall retain at most 100 recent samples per device. | Bounded concurrent queue prevents unbounded growth. |
| FR-55 | Validation errors shall return HTTP 400 with a readable `ProblemDetails` response. | API exception middleware handles validation, duplicate, and node transport errors. |
| FR-56 | Requests for missing devices or nodes shall return HTTP 404. | API exception middleware and controller actions handle missing IDs. |

## 6. Non-functional requirements

| ID | Category | Requirement |
|---|---|---|
| NFR-01 | Usability | A new user shall see a clear empty state with an Add node action when no server nodes are configured; devices are added from within a node. |
| NFR-02 | Responsiveness | The management UI shall refresh nodes and fleet state every two seconds without resetting an open editor. |
| NFR-03 | Resource safety | Recent telemetry shall be bounded, and every device shall have only one active runtime loop. |
| NFR-04 | Security | Server endpoints and the WAGO PLC (SaaS) tenant ID shall be stored on nodes as non-secret settings that may be returned by the API, while activation keys and MQTT passwords shall be persisted per device in SQLite, excluded from API responses and logs, and protected as sensitive database content. |
| NFR-05 | Transport security | WAGO Cloud traffic shall use Azure MQTT/TLS on outbound port 8883. WAGO PLC and WAGO PLC (SaaS) traffic shall support configurable TCP or system-trusted TLS broker ports on their nodes. |
| NFR-06 | Reliability | Configuration writes shall use SQLite transactions and EF Core migrations. |
| NFR-07 | Maintainability | Protocol formatting, signal generation, persistence, runtime, transport, API, and UI concerns shall be separated. |
| NFR-08 | Testability | Signal generation, protocol envelopes, validation, persistence, and multi-device execution shall have automated tests. |
| NFR-09 | Portability | Backend and frontend shall build on supported Windows, Linux, or macOS development environments. |
| NFR-10 | Performance | The MVP targets tens of devices with intervals of at least 500 ms; large-scale load claims require a separate benchmark. |

## 7. Security and operational constraints

- The application has no built-in user authentication in this version. Run it on a trusted development workstation or private test network, not on a public interface.
- Activation keys and MQTT passwords persist across application restarts. The SQLite database is credential-bearing and must be protected with filesystem permissions and appropriate backup controls.
- The SQLite database contains server node endpoints and WAGO PLC (SaaS) tenant IDs, device names (which are WAGO PLC MQTT usernames and part of WAGO PLC (SaaS) usernames), cloud device IDs, and per-device credentials and is excluded from source control.
- Cloud tests require valid WAGO Cloud device registrations, correct system time, and outbound MQTT/TLS access. WAGO PLC and WAGO PLC (SaaS) tests require a reachable on-premise or SaaS broker and a WAGO Protocol-compatible cloud application.
- MQTT TLS uses the host system trust store; a custom CA-file workflow is not included in this version.
- Automatically retrying an invalid credential or unreachable node endpoint does not correct it; update the affected device's credentials or the server node's endpoint.

## 8. MVP acceptance checklist

- [x] Project created from the Angular and ASP.NET Core template.
- [x] Persisted server nodes own IoT Hub hostnames or MQTT broker host/port/TLS settings.
- [x] Devices are added from within a server node and shown in a collapsible tree, including empty nodes.
- [x] Multiple devices publish independently.
- [x] Device and tag editor with server-side validation.
- [x] Individual, per-node, and fleet-wide lifecycle controls.
- [x] Live current values and bounded recent telemetry.
- [x] WAGO protocol negotiation, configuration, and telemetry messages.
- [x] EF Core SQLite persistence with node migration and deduplicating legacy JSON import.
- [x] Per-node endpoint editing with child runtime recreation and cascade deletion with confirmation.
- [x] Per-device cloud device ID and activation-key configuration.
- [x] Per-device activation keys persisted in SQLite without API disclosure.
- [x] WAGO PLC on-premise MQTT transport with name-based topics and JSON `ClientId`, and a fresh random MQTT client UUID on each connection.
- [x] Required per-device MQTT password persisted in SQLite without API disclosure; the trimmed PLC name is the on-premise MQTT username.
- [x] WAGO PLC (SaaS) transport with required tenant ID on the server node, `{node.tenantId}/{device name}` MQTT username, unchanged `{CID}`/JSON `ClientId`, random connection UUID, node-persisted `Nodes.TenantId`, and tenant migration from devices to nodes via `AddWagoPlcSaasTenant` and `MoveWagoPlcSaasTenantToNodes`.
- [x] Requirements and architecture documentation.
- [x] 37 backend unit/integration tests passing and Angular production build.

## 9. Recommended next increments

1. Add offline queues and reconnect backfill with configurable limits.
2. Support multiple collections and cloud-driven interval commands.
3. Add scenario playback, CSV import/export, and deterministic random seeds.
4. Add authenticated users and role-based access before shared deployment.
5. Add live WAGO Cloud and WAGO SCADA contract-test environments and publish compatibility results per release.
