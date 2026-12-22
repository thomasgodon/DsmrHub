# DsmrHub

DsmrHub reads Dutch/Belgian Smart Meter (DSMR) telegrams from a serial port (or a built-in
simulator) and fans the parsed readings out to a configurable set of sinks: your **MQTT** broker
(the hub is a client), a **KNX** bus, **Azure IoT Hub**, and **UDP**. It also serves an optional
read-only **web dashboard** that shows every DSMR value live.

The codebase follows a Domain-Driven Design / Clean Architecture layout: a rich domain model
decoupled from the parsing library, an application layer of use cases and ports, an infrastructure
layer of adapters, and a thin host. Readings are dispatched to the sinks as a domain event via
[MediatR](https://github.com/jbogard/MediatR).

## Solution layout

```
DsmrHub.slnx
├─ DsmrHub.Domain          Entities, value objects, domain events. No external dependencies
│                          (except MediatR.Contracts for the notification marker).
├─ DsmrHub.Application     Ports (ITelegramParser, IMeterReadingSource, IOutputStatusProvider) and the
│                          TelegramIngestionService use case. Depends only on Domain + MediatR.
├─ DsmrHub.Infrastructure  Adapters: in-house DSMR/e-MUCS P1 parser, serial + simulator sources, and one
│                          MediatR notification handler per sink (MQTT, KNX, IoT Hub, UDP) plus the
│                          dashboard snapshot handler.
├─ DsmrHub                 Web host (composition root): wiring, configuration, Worker, and the
│                          dashboard endpoints (static page, Server-Sent Events, output status).
└─ DsmrHub.Tests           xUnit tests for value objects, the aggregate, telegram mapping, and the
                           KNX and MQTT sinks (no bus or broker needed).
```

Dependency direction is enforced by project references: `Domain ← Application ← Infrastructure ← Host`.

## Pipeline

```
IMeterReadingSource (serial | simulator)
    → raw telegram string
    → TelegramIngestionService
    → ITelegramParser  (DsmrTelegramParser: in-house P1 parse + CRC16 check → MeterReading)
    → IPublisher.Publish(MeterReadingReceived)
    → INotificationHandler<MeterReadingReceived>  ×  { MQTT, KNX, IoT Hub, UDP, Dashboard }
```

Each sink handler is gated by its own `Enabled` flag, so disabled sinks are no-ops. The MQTT and KNX
handlers only hand the reading over; the actual network I/O runs in the background (see Sink notes).

The handlers run one after the other through `IsolatingNotificationPublisher`: a sink that throws is
logged and the remaining sinks still get the reading. That isolates failures, not slowness: the UDP
and IoT Hub sinks still do their I/O inside the handler, so a hanging send delays the sinks after it.

## Web dashboard

When `DashboardOptions:Enabled` is `true` (the default), the host binds Kestrel to
`DashboardOptions:Port` (default `8080`) and serves a single-page, read-only dashboard at
`http://<host>:<port>/` showing **all** DSMR values: identity, energy registers, live power,
per-phase voltage/current/power, gas, water, every M-Bus channel, the long power-failure log and the
monthly max-demand history. Any value missing from the telegram (or that could not be parsed) simply
renders blank ("—").

The dashboard's `MeterReadingDashboardHandler` projects each reading to a `DashboardSnapshot` and
pushes it as JSON over **Server-Sent Events** (`/events`); the page updates on every telegram with no
polling. When `DashboardOptions:Enabled` is `false`, no HTTP port is bound and the host behaves like a
plain worker.

A pill in the header shows the MQTT output: **disabled**, **not configured** (enabled, but an option
is missing or wrong), **connecting** or **connected**; its tooltip has the broker's host and port and
the time of the last state publish. The page asks `GET /api/status` every 3 s for it, so it follows
the broker within a few seconds also while the meter is silent. The response carries host and port,
never the user name or the password:

```json
{ "outputs": [ { "name": "mqtt", "state": "connected", "enabled": true, "connected": true,
                 "host": "mqtt.example.lan", "port": 8883, "lastPublish": "2026-12-22T19:40:20+00:00" } ] }
```

## Domain model

`MeterReading` is the aggregate root. Measurements are unit-aware value objects that validate their
own invariants: `EnergyValue` (kWh), `PowerValue` (kW, with a `Watts` helper), `VoltageValue` (V),
`CurrentValue` (A), `GasVolume` / `WaterVolume` (m3). Per-phase data (incl. voltage sags/swells) is
grouped in `ElectricityPhase`; electricity, gas and water measurements live in `ElectricityReading` /
`GasReading` / `WaterReading`, and every M-Bus channel is also preserved verbatim in `MBusDevices`.
`ElectricityReading` additionally captures the Fluvius e-MUCS extras: power-failure counts and log,
breaker state, limiter/fuse thresholds, and the monthly max-demand history. A raw telegram is
tokenised by OBIS code (`P1Telegram`, CRC16-validated) and mapped to this model in one place —
`MeterReadingFactory` (infrastructure) — so the rest of the code is OBIS-agnostic.

## Requirements

- .NET 10 SDK (LTS)

## Build, test, run

```pwsh
dotnet build DsmrHub.slnx
dotnet test  DsmrHub.slnx
dotnet run --project DsmrHub
```

To run the built-in synthetic simulator instead of reading a serial port, set
`DsmrOptions:UseSimulator` to `true`. It generates a continuously-varying telegram for a full
three-phase meter that exercises **every** value the system can surface — climbing energy/return
registers, fluctuating per-phase power/voltage/current with sag/swell counters, running-month and
monthly max-demand history, power-failure counts and event log, breaker/limiter/fuse info, and both
gas and water M-Bus devices. It flows through the same pipeline to every sink and the dashboard, so no
meter hardware is required.

## Running with Docker

A multi-stage `Dockerfile` publishes a framework-dependent image on `mcr.microsoft.com/dotnet/aspnet:10.0`
and runs as the non-root `$APP_UID` user. The dashboard is exposed on port `8080`.

Config is supplied via environment variables using the standard double-underscore convention
(`Section__Key`, e.g. `DsmrOptions__ComPort`).

### Quickstart (docker compose)

`docker-compose.yml` passes a host serial adapter into the container and maps the dashboard port:

```pwsh
docker compose up -d
```

Then open `http://localhost:8080`. Adjust the `devices:` host path (`/dev/ttyUSB0`,
`/dev/ttyAMA0`, `/dev/serial/by-id/...`) and the `environment:` overrides to match your setup.

### docker run

```pwsh
# Real meter: pass the serial device through and point ComPort at it
docker run -d --name dsmrhub --device=/dev/ttyUSB0 `
  -e DsmrOptions__ComPort=/dev/ttyUSB0 -p 8080:8080 `
  ghcr.io/thomasgodon/dsmrhub:latest

# No hardware: run the built-in synthetic simulator
docker run --rm -e DsmrOptions__UseSimulator=true -p 8080:8080 `
  ghcr.io/thomasgodon/dsmrhub:latest
```

Note: serial port reads require a Linux host with the P1 USB cable attached — Docker `--device`
passthrough is not available on Docker Desktop for Windows/macOS, so use `UseSimulator`
(or the UDP source) when running there.

## Releases

The **Docker Publish** workflow (`.github/workflows/docker-publish.yml`) builds the image and
pushes it to `ghcr.io/thomasgodon/dsmrhub`:

| Trigger                                   | Tags published                              |
|-------------------------------------------|---------------------------------------------|
| Every commit on `main`                    | `unstable`                                  |
| A release, i.e. a pushed `vX.Y.Z` tag     | full version, `major.minor`, and `latest`   |

`latest` therefore always points at the newest release; use `unstable` to run the current
state of `main`. Create a release from the GitHub UI (with a new `vX.Y.Z` tag) or push the tag:

```pwsh
git tag v1.0.0
git push origin v1.0.0
```

The **Integration Tests** workflow (`.github/workflows/integration-tests.yml`) restores, builds
and runs `dotnet test` against `DsmrHub.slnx`, with test results uploaded as an artifact. It runs
on PRs to `main`, and Docker Publish calls it first on every push to `main` and every release
tag: the image is only built and pushed when the tests pass.

## Configuration

All configuration lives in `DsmrHub/appsettings.json`. Every sink is disabled by default.

| Section            | Purpose                                                               |
|--------------------|-----------------------------------------------------------------------|
| `DsmrOptions`   | Serial port (`ComPort`, `BaudRate`, `Parity`, `StopBits`, `DataBits`, `ReceiveTimeout`) and simulator (`UseSimulator`, `SimulationRateInSeconds`). |
| `DashboardOptions` | `Enabled` (bind the web dashboard, default `true`) and `Port` (default `8080`). |
| `MqttOptions`   | Client connection to your MQTT broker: `Enabled`, `Host`, `Port`, `Username`, `Password`, `UseTls`, `CaCertificatePath`, `AllowUntrustedCertificates`, `ClientId`, `TopicPrefix`, `DiscoveryEnabled`, `DiscoveryPrefix`, `MinPublishInterval`, `HeartbeatInterval`. See the MQTT sink note. |
| `UdpOptions`    | `Enabled`, `Host`. Values are broadcast to fixed ports 10000–10033.      |
| `IotHubOptions` | `IotDevices[]` — DPS-provisioned devices (`IdScope`, `DeviceId`, keys, `ProvisioningUri`, `SendInterval`). The reading is sent as JSON. |
| `KnxOptions`    | `Enabled`, `Host`, `Port`, optional `IndividualAddress` (e.g. `"1.1.1"`; leave empty to use the address the IP interface assigns to the tunnel), and `GroupAddressMapping` (capability → KNX group address). |

### Sink notes

- **MQTT** connects as a client to the broker at `MqttOptions:Host` (the hub no longer runs a broker
  of its own). `Port` defaults to `1883`, or `8883` with `UseTls`; `ClientId` defaults to
  `TopicPrefix` (default `dsmrhub`) and must be unique on the broker. `MqttPublisher` (a hosted
  service) owns the connection: the handler only hands over the latest reading, so a slow, dead or
  wrongly configured broker never delays the serial ingestion or another sink. A failed connect is
  retried after 1, 2, 4, 8, 16 and then every 30 s, with one log line per state change.
  `<TopicPrefix>/status` carries `online` / `offline` (QoS 1, retained); `offline` is also the last
  will, so the broker reports a hub that died.
  `<TopicPrefix>/meter/availability` (QoS 1, retained) is `online` while the meter delivers telegrams
  and `offline` when none was parsed for 10 s.
  `<TopicPrefix>/meter/state` (QoS 0, retained) is one flat JSON object with every value: `snake_case`
  keys, numbers in W, kWh, V, A and m³, and `null` (never `0`) for a value the meter does not
  deliver. It is published when it differs from the last one sent, at most once per
  `MinPublishInterval` (default 1 s) and at least once per `HeartbeatInterval` (default 1 min);
  nothing is published to it while the meter is offline.
  With `DiscoveryEnabled` (default `true`) the hub announces the meter to Home Assistant with one
  device-based discovery message on `<DiscoveryPrefix>/device/<TopicPrefix>_meter/config` (QoS 1, not
  retained): one device with an entity per value the meter actually delivers, with units, device
  classes and state classes. It is sent once the first telegram is in, after every reconnect, when a
  value shows up for the first time, and 1 to 5 s after Home Assistant's birth message
  (`<DiscoveryPrefix>/status` = `online`, the hub's only subscription).
  With `UseTls` the broker's certificate is always checked (chain and host name). Point
  `CaCertificatePath` at a PEM file to trust a private CA or a self-signed broker certificate;
  `AllowUntrustedCertificates` is a last resort that encrypts without proving who the broker is.
  A missing `Host`, an invalid `TopicPrefix` (only letters, digits, `_` and `-`) or an unreadable CA
  file logs one error and leaves MQTT off; the rest of the hub keeps running. A password sent over
  plain MQTT to another machine logs a warning at start.
- **UDP** preserves the original fixed port assignments (e.g. `10015` = power delivered in kW,
  `10033` = gas delivered in m3). Every port is sent on each reading; absent values send an empty payload.
- **KNX** `GroupAddressMapping` keys must match the capability names (`PowerDelivered`,
  `EnergyDeliveredTariff1`, `GasDelivered`, …). Byte encodings and scale factors match the bus
  expectations (power in W, energy in kWh). The running-month peak (`1-0:1.6.0`) is a power: KNX key
  `PowerDeliveredMaxRunningMonth` (W float).
  `ElectricityTariff` (DPT 1.024, 1 = tariff 1) and `GasValvePosition` (DPT 1.001) are sent as 1-bit values.
  A requested `IndividualAddress` already held by another tunnel is logged as a warning and ignored.
  The KNX handler only queues values; `KnxBusPublisher` (a hosted service that owns the tunnel) writes
  them on its own background loop, so a slow or stuck bus never delays the serial ingestion. The queue
  keeps only the newest value per address (outdated values are never sent) and skips values equal to the
  last one on the bus. Each write waits up to 2 s for the interface's confirmation; failures are logged
  and retried, and after 3 failures in a row the tunnel is reconnected. A write the bus acknowledges
  negatively (no TP device listens to that address) still counts as sent and is logged once per address.
- **IoT Hub** serializes the `MeterReading` to JSON with `System.Text.Json`.

## Known warnings

The Azure IoT Hub 1.x client (and KNX SDK) pull in transitive packages flagged by NuGet audit
(`log4net`, `System.Drawing.Common`, `System.Security.Cryptography.Xml`). These are build-time
`NU1902/NU1904` warnings only. Moving to the Azure IoT 2.x client (a separate API migration) would
retire them.

> **MediatR licensing:** MediatR is commercially licensed for production use above its revenue
> threshold. Review the license before deploying commercially.
