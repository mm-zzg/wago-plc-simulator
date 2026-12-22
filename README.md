# WAGO Cloud Device Simulator

A multi-device telemetry simulator built from the **Angular and ASP.NET Core** template. It includes a credential-free local preview mode and a WAGO Cloud transport that negotiates the WAGO Messaging Protocol and publishes collection/tag telemetry over MQTT/TLS.

## Included

- Multiple independent devices with individual and fleet-wide start/stop.
- Device, collection, and tag editor.
- REAL, DWORD, BOOL, and STRING tags.
- Sine, random-walk, counter, constant, and toggle signals.
- Current values, connection status, error/retry state, and recent telemetry.
- WAGO `DeviceHello`, `DeviceInfo`, `DeviceState`, `TagConfiguration`, and `TagValues` messages.
- EF Core SQLite persistence for devices, tags, and the shared subscription hostname.
- One shared WAGO Cloud subscription configuration with per-device cloud IDs.
- Automated backend tests and an Angular production UI.

## Documentation

- [Requirements](docs/requirements.md)
- [Architecture](docs/architecture.md)

## Prerequisites

- .NET 10 SDK
- Node.js 22 LTS with npm (use a release supported by Angular 22)
- A WAGO Cloud subscription and pre-registered devices only for real cloud publishing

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

On first launch, three stopped preview devices are created. Select **Start all** to generate local telemetry without any WAGO Cloud credentials.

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

## Configuration storage

Configuration is stored in `App_Data/simulator.db` using EF Core migrations. The database contains `Devices`, `Tags`, and `Subscriptions` tables and is created automatically at startup. If the database is empty and a legacy `App_Data/devices.json` file exists, its devices are imported once; the JSON file is left unchanged.

The `Subscriptions` table stores one shared IoT Hub hostname. Activation keys are held only in server memory, are never returned by the API, and must be re-entered after restarting the application.

## Connect a real WAGO Cloud device

1. In WAGO Cloud Device Management, register the simulated devices and copy the shared IoT Hub hostname, each device ID, and the shared activation key.
2. Open **Subscription** in the fleet toolbar and enter the hostname and activation key.
3. Add or edit a simulator device, select **WAGO Cloud** transport, and enter only its unique cloud device ID.
4. Configure the collection, tags, and interval. Saving subscription settings stops all cloud devices.
5. Permit outbound MQTT/TLS traffic on port 8883 and ensure the host clock is synchronized.
6. Start the device. Its status changes from `connecting` to `running` after protocol negotiation and configuration.

## REST API

```text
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
GET    /api/subscription
PUT    /api/subscription
```

Validation errors return HTTP 400 as `ProblemDetails`; unknown device IDs return HTTP 404.

## Verify

```powershell
dotnet test WagoCloudDeviceSimulator.slnx --configuration Release
Push-Location ClientApp
npm run build
Pop-Location
```

Create a production publish:

```powershell
dotnet publish WagoCloudDeviceSimulator.csproj --configuration Release --output publish
```

Run the published application:

```powershell
dotnet publish/WagoCloudDeviceSimulator.dll
```

## Important limitations

This MVP does not execute PLC programs or implement firmware update, remote access, custom cloud commands, offline backfill, multiple collections per device, GZIP protocol variants, Sparkplug, x.509, or DPS. Collections use `iec_only` sampling control because cloud-originated interval changes are not implemented.

There is no built-in UI/API authentication. Use the simulator only on a trusted development machine or private test network. Live WAGO Cloud interoperability requires testing with your subscription and device credentials; the automated suite is credential-free.
