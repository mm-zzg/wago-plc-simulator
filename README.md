# WAGO Cloud Device Simulator

A multi-device telemetry simulator built from the **Angular and ASP.NET Core** template. It supports WAGO Cloud publishing through Azure IoT Hub and **WAGO PLC** publishing to either an on-premise MQTT broker (`wagoPlc`) or a SaaS MQTT broker (`wagoPlcSaas`, **WAGO PLC (SaaS)**). All transports use **WAGO Protocol** negotiation. Only PLC messages add a top-level `ClientId` to the JSON body. The fleet view presents devices as a collapsible tree under persisted server nodes: each node owns either an IoT Hub hostname or an MQTT broker address, port, and TLS mode (plus the required tenant ID for WAGO PLC (SaaS)), while every device under it keeps its own credentials.

## Included

- Persisted server nodes for IoT Hub and MQTT broker endpoints (WAGO PLC on-premise and WAGO PLC (SaaS)), with dedicated Add node, Edit node, and Delete node actions.
- Multiple independent devices managed inside each node, with per-node Add device and individual, per-node, or fleet-wide start/stop.
- Device, collection, and tag editor.
- REAL, DWORD, BOOL, and STRING tags.
- Sine, random-walk, counter, constant, and toggle signals.
- Current values, connection status, error/retry state, and recent telemetry.
- WAGO `DeviceHello`, `DeviceInfo`, `DeviceState`, `TagConfiguration`, and `TagValues` messages.
- EF Core SQLite persistence for server nodes, devices, tags, node endpoints, and per-device settings.
- Per-device cloud device IDs and SQLite-persisted activation keys in the device editor.
- A new random MQTT client UUID per PLC connection and required password authentication, with broker port, optional TLS, and the WAGO PLC (SaaS) tenant ID owned by the MQTT broker node. On-premise WAGO PLC uses the trimmed PLC name as the MQTT username; WAGO PLC (SaaS) uses `{node.tenantId}/{device name}` with a required tenant ID on the SaaS server node.
- Automated backend tests, API smoke checks, and an Angular production UI.

## Documentation

- [Requirements](docs/requirements.md)
- [Architecture](docs/architecture.md)

## Prerequisites

- .NET 10 SDK
- Node.js 22 LTS with npm (use a release supported by Angular 22)
- A WAGO Cloud subscription and pre-registered devices only for real cloud publishing
- An on-premise or SaaS MQTT 3.1.1 broker and WAGO Protocol-compatible cloud application only for WAGO PLC publishing

## Run locally

From the repository root:

```powershell
dotnet restore
dotnet tool restore --tool-manifest dotnet-tools.json
Push-Location ClientApp
npm install
Pop-Location
dotnet run
```

The development profile launches the Angular development server through the ASP.NET Core SPA integration. Use the HTTPS URL printed by the application. The default backend profile uses `https://localhost:7192`, and Angular uses `https://localhost:44426`.

No server nodes or devices are created on first launch. Select **Add node** to create an IoT Hub or MQTT broker node, then use **Add device** inside that node to configure a simulated device.

### Troubleshooting: `Couldn't start the SPA development server`

This message means the backend is running but Angular did not start; it is not an API controller error. Verify the npm dependencies and development certificate, then test Angular directly:

```powershell
Push-Location ClientApp
npm install
node aspnetcore-https
npm start
Pop-Location
```

After Angular reports `https://localhost:44426`, stop that test process with `Ctrl+C` and run `dotnet run` again from the repository root. Also check that no other process is using port `44426` and that the terminal or IDE inherits Node.js on its `PATH`.

## Install as a Windows service

Run PowerShell as Administrator from the repository root:

```powershell
.\scripts\install-windows-service.ps1
```

The script publishes the application, copies it to `C:\Program Files\WagoCloudDeviceSimulator`, registers the `WagoCloudDeviceSimulator` Windows service, configures restart-on-failure recovery, and starts it. Open `http://localhost:5883`. The service stores its SQLite database in `C:\Program Files\WagoCloudDeviceSimulator\App_Data`.

Optional parameters:

```powershell
.\scripts\install-windows-service.ps1 -Port 9090 -ListenAddress localhost -InstallDir "D:\Apps\WagoCloudDeviceSimulator" -ServiceName WagoCloudDeviceSimulator
```

Re-running the script stops and replaces the existing service while preserving `App_Data`. To remove the service:

```powershell
Stop-Service WagoCloudDeviceSimulator
sc.exe delete WagoCloudDeviceSimulator
```

## Run with Docker Compose

Docker Engine with the Compose plugin is required. From the repository root:

```powershell
docker compose up --build -d
```

Open `http://localhost:8080`. To use another host port, set `SIMULATOR_HTTP_PORT` before starting Compose:

```powershell
$env:SIMULATOR_HTTP_PORT = "9090"
docker compose up --build -d
```

The `simulator-data` named volume mounts `/app/App_Data`, preserving the SQLite database, device definitions, activation keys, and MQTT passwords when the container is recreated. `docker compose down` preserves this volume; `docker compose down -v` permanently deletes the stored configuration and credentials. The simulator makes outbound MQTT connections; no additional inbound container port is required for WAGO PLC devices.

Useful commands:

```powershell
docker compose logs -f simulator
docker compose down
```

The container serves HTTP on port 8080. Use a TLS-enabled reverse proxy when exposing it beyond a trusted local environment.

## Publish and deploy with GitHub Actions

Workflows in `.github/workflows`:

- `Publish Docker image`: builds and pushes `ghcr.io/<owner>/<repo>` on pushes to `master`, `v*` tags, and manual runs.
- `Generate SSH deploy key`: manual workflow that generates an Ed25519 key pair and stores `SSH_PRIVATE_KEY` as a repository secret and `SSH_PUBLIC_KEY` as a repository variable.
- `Deploy to SSH server`: manual workflow that deploys a published image tag to the SSH server, configures nginx as a reverse proxy, and obtains a Let's Encrypt certificate for the same domain as `SSH_HOST`.

One-time setup:

1. Create the repository secret `ENVIRONMENT_ADMIN_TOKEN` (Settings → Secrets and variables → Actions). Use a fine-grained personal access token scoped to this repository with `Secrets: Read and write` and `Variables: Read and write` repository permissions (or a classic token with the `repo` scope). The token is used only to manage repository secrets and variables because `GITHUB_TOKEN` cannot write them; you can delete it after key generation.
2. Run **Generate SSH deploy key**. Copy the public key from the run summary and append it to `~/.ssh/authorized_keys` for the deployment user on the server. Re-run with `overwrite` enabled to rotate the key pair.
3. Configure these repository variables (Settings → Secrets and variables → Actions → Variables):
   - `SSH_HOST` (required): SSH hostname and HTTPS domain. It must be a DNS name pointing to the server, not an IP address; the Let's Encrypt certificate uses this exact domain.
   - `SSH_USER` (required): SSH login user. It must be `root` or have passwordless `sudo` access.
   - `CERTBOT_EMAIL` (required): email address for the Let's Encrypt account.
   - `SSH_PORT` (optional, default `22`).
   - `APP_PORT` (optional, default `8080`): loopback port on the server mapped to container port 8080. It must not be 80, 443, or `SSH_PORT`.
   - `SSH_KNOWN_HOSTS` (optional): known_hosts entries used to pin the server host key. If omitted, the first SSH connection uses `StrictHostKeyChecking accept-new`.
4. Make sure DNS for `SSH_HOST` resolves to the server and inbound ports 80/443 (plus the SSH port) are reachable. On first deployment the remote script installs nginx, certbot, and Docker when missing, enables their services, opens ports 80/443 in an active ufw/firewalld configuration, issues the certificate with the webroot HTTP-01 challenge, installs a renewal hook that reloads nginx, and runs the `wago-plc-simulator` container with the `wago-plc-simulator-data` volume mounted at `/app/App_Data`.

Publish an image first, then run **Deploy to SSH server** and choose an `image_tag` (default `latest`). The workflow validates the configuration, uploads `scripts/deploy-remote.sh` over SSH, pulls `ghcr.io/<owner>/<repo>:<tag>` using a short-lived `GITHUB_TOKEN`, restarts the container on `127.0.0.1:${APP_PORT}`, writes `/etc/nginx/conf.d/wago-plc-simulator.conf` (HTTP-to-HTTPS redirect plus HTTPS reverse proxy), and verifies `https://${SSH_HOST}/` from the server. The database remains in the `wago-plc-simulator-data` Docker volume across redeployments.

## Configuration storage

Configuration is stored in `App_Data/simulator.db` using EF Core migrations. The database contains `Nodes`, `Devices`, and `Tags` tables and is created automatically at startup. Each node row owns its transport and endpoint: an IoT Hub hostname for WAGO Cloud, or a broker hostname, port, TLS flag, and required SaaS tenant ID for WAGO PLC (SaaS) nodes (stored empty for other transports). Each device row references its node through `NodeId` and stores its cloud device ID and activation key or its PLC name and MQTT password. If the database is empty and a legacy `App_Data/devices.json` file exists, its devices are imported once and deduplicated into server nodes matching their transport and endpoint; the JSON file is left unchanged.

The `PerDeviceCloudCredentials` migration copied the previous shared hostname onto existing device rows before removing the obsolete `Subscriptions` table. `PersistDeviceActivationKeys` adds `Devices.ActivationKey`. `AddWagoPlcMqttConfiguration` adds the MQTT port, username, password, and TLS flag, defaulting existing devices to port 1883. `RemovePreviewTransport` removes devices that used the discontinued local preview transport. `AddServerNodes` creates the `Nodes` table, moves shared endpoint settings from existing devices into deduplicated nodes while preserving credentials and tags, links devices through `Devices.NodeId` with cascade delete, and drops the old per-device endpoint columns. `RemovePlcMqttUsername` drops the obsolete `Devices.MqttUsername` column, preserving passwords and tags; WAGO PLC devices now use their device name as the MQTT username. `AddWagoPlcSaasTenant` adds `Devices.TenantId` with a default of empty, which stored the required tenant for WAGO PLC (SaaS) devices. `MoveWagoPlcSaasTenantToNodes` moves that tenant to the server node: it adds `Nodes.TenantId` with a default of empty, copies any non-empty tenant from child devices to WAGO PLC (SaaS) nodes, and drops `Devices.TenantId`.

Editing a node endpoint or SaaS tenant stops and recreates all affected child device runtimes with the updated address or tenant while preserving their credentials and tags. Deleting a node removes its child devices after confirmation in the UI.

Activation keys and MQTT passwords are stored in SQLite and restored after restart, but are never returned by the API. A blank activation key or MQTT password during an update preserves the saved secret. WAGO PLC devices require an MQTT password; on-premise nodes use their device name as the MQTT username, while SaaS nodes use `{node.tenantId}/{device name}`. A node's `tenantId` is a non-secret field and is returned by the API. Protect `App_Data/simulator.db` as a credential-bearing file.

## Connect a real WAGO Cloud device

1. In WAGO Cloud Device Management, register each simulated device and copy its IoT Hub hostname, cloud device ID, and activation key.
2. Select **Add node**, choose **WAGO Cloud (Azure IoT Hub)**, and enter the IoT Hub hostname. Use **Edit node** to point the node at a different hostname; this stops and recreates all child device runtimes with the new endpoint.
3. Use **Add device** inside that node and enter the device's cloud device ID and activation key in **Device configuration**. When editing, a blank key preserves the device's current saved key.
4. Configure the collection, tags, and interval. Editing a device stops and replaces only that device's runtime.
5. Permit outbound MQTT/TLS traffic on port 8883 and ensure the host clock is synchronized.
6. Start the device. Its status changes from `connecting` to `running` after protocol negotiation and configuration.

## Connect a WAGO PLC through an on-premise MQTT broker

1. Select **Add node**, choose **WAGO PLC (on-premise MQTT)**, and enter the broker hostname or IP, port, and whether to use TLS. Enable TLS only when the broker presents a certificate trusted by the host's system CA store. Editing the node endpoint stops and recreates all child device runtimes.
2. Use **Add device** inside that node and enter a unique PLC name. Names cannot contain `/`, `+`, `#`, or NUL (`U+0000`). The simulator trims surrounding whitespace and uses the result as the MQTT username, WAGO topic segment `{CID}`, and top-level `ClientId` in every PLC JSON payload, including `DeviceHello`.
3. Enter the required MQTT password. When editing, leave it blank to keep the saved password.
4. Configure the collection, tags, and interval, then start the device.
5. Configure the WAGO Protocol-compatible cloud application to respond to `{CID}/CloudHello` with a supported uncompressed protocol version.

The simulator publishes `DeviceHello` to `{CID}/DeviceHello` and subscribes to `{CID}/CloudHello`. After negotiation, version 1.0 uses `{CID}/{MessageType}`; later versions use `{major.minor}/{CID}/{MessageType}`, such as `1.2/{CID}/TagValues`. Device information, state, and complete tag configuration are sent once after negotiation, followed by periodic tag values. The MQTT client ID is not editable. Each connection, including a reconnect, uses a new random UUID. This UUID never replaces the PLC name in topics or payloads. WAGO Cloud messages are unchanged.

## Connect a WAGO PLC through a SaaS MQTT broker

1. Select **Add node**, choose **WAGO PLC (SaaS)**, and enter the broker hostname or IP, port, whether to use TLS, and the required tenant ID. The tenant ID cannot exceed 128 characters and cannot contain `/` or NUL (`U+0000`); surrounding whitespace is trimmed. The endpoint fields and optional system-trusted TLS behave like the on-premise WAGO PLC node. Editing the node endpoint or tenant stops and recreates all child device runtimes.
2. Use **Add device** inside that node and enter a unique PLC name. Names cannot contain `/`, `+`, `#`, or NUL (`U+0000`). The trimmed PLC name remains the WAGO topic segment `{CID}` and the top-level `ClientId` in every PLC JSON payload, including `DeviceHello`. The device editor has no tenant field.
3. Enter the required MQTT password. When editing, leave it blank to keep the saved password.
4. Configure the collection, tags, and interval, then start the device.

The MQTT username for a SaaS device is `{node.tenantId}/{device name}`, using the tenant configured on its server node and the trimmed device name; on-premise WAGO PLC devices still use the device name. The MQTT client ID is not editable, and each connection, including a reconnect, uses a new random UUID. Topic patterns, protocol negotiation, and the `{CID}` payload segment are identical to the on-premise transport.

## REST API

```text
GET    /api/nodes
GET    /api/nodes/{id}
POST   /api/nodes
PUT    /api/nodes/{id}
DELETE /api/nodes/{id}

GET    /api/devices
GET    /api/devices/{id}
POST   /api/devices
PUT    /api/devices/{id}
DELETE /api/devices/{id}
POST   /api/devices/{id}/start
POST   /api/devices/{id}/stop
POST   /api/devices/start-all
POST   /api/devices/stop-all
GET    /api/devices/{id}/telemetry?take=25
```

Node requests contain `transport`, `hostname`, `mqttPort`, and `mqttUseTls`; WAGO PLC (SaaS) node requests also require a non-empty `tenantId` (maximum 128 characters, no `/` or NUL, trimmed). Cloud nodes normalize port to 1883 and TLS to false. `transport` is `wagoCloud`, `wagoPlc`, or `wagoPlcSaas`. Node uniqueness includes transport type: transport plus case-insensitive hostname for WAGO Cloud, and transport plus case-insensitive hostname, port, and TLS flag for WAGO PLC, while WAGO PLC (SaaS) nodes also include tenant ID so the same endpoint with different tenants is allowed. `tenantId` is returned in node responses. Node transport cannot be changed after creation. Updating a node stops and recreates all child device runtimes, and changing a SaaS node's tenant recreates child runtimes while preserving device credentials and tags. Deleting a node cascades to its devices.

Device requests contain `nodeId` plus per-device settings and credentials; endpoint fields and the SaaS `tenantId` are inherited from the node and are not part of device upsert or response DTOs. WAGO PLC devices require an MQTT password; on-premise devices use the device name as the MQTT username, while WAGO PLC (SaaS) devices use `{node.tenantId}/{device name}`. Device names are globally unique, while cloud device IDs are unique per node. Device responses never expose activation keys or MQTT passwords.

Validation errors return HTTP 400 as `ProblemDetails`; unknown node or device IDs return HTTP 404. Node and device deletions return HTTP 204.

## Verify

```powershell
dotnet test WagoCloudDeviceSimulator.slnx --configuration Release
Push-Location ClientApp
npm run build
Pop-Location
```

Current verification: the 37-test backend suite passed, Angular production build passed, EF Core reported no pending model changes, and API/browser smoke checks verified node CRUD, per-node device creation, node endpoint and SaaS tenant updates with runtime recreation, cascade deletion, the empty state, required WAGO PLC MQTT passwords with device-name usernames, WAGO PLC (SaaS) node tenant validation and `{node.tenantId}/{device name}` usernames, edit-form password retention, legacy JSON import, the `RemovePlcMqttUsername`, `AddWagoPlcSaasTenant`, and `MoveWagoPlcSaasTenantToNodes` migrations, and secret non-disclosure.

Create a production publish:

```powershell
dotnet publish WagoCloudDeviceSimulator.csproj --configuration Release --output publish
```

Run the published application:

```powershell
dotnet publish/WagoCloudDeviceSimulator.dll
```

## Important limitations

This MVP does not execute PLC programs or implement firmware update, remote access, custom cloud commands, offline backfill, multiple collections per device, GZIP protocol variants, Sparkplug, x.509, DPS, custom MQTT CA files, or MQTT WebSocket connections. Collections use `iec_only` sampling control because cloud-originated interval changes are not implemented.

There is no built-in UI/API authentication. Use the simulator only on a trusted development machine or private test network. Live WAGO Cloud interoperability requires testing with your subscription and device credentials. The WAGO PLC and WAGO PLC (SaaS) transports were exercised against a temporary local MQTT broker and simulated cloud responder, but interoperability with production on-premise or SaaS WAGO SCADA installations still requires validation in your environment.
