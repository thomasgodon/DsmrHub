# DsmrHub

DsmrHub reads Dutch/Belgian Smart Meter (DSMR) telegrams from a serial port (or a built-in
simulator) and publishes the parsed readings to your **MQTT** broker: the hub is a client and
announces the meter to **Home Assistant** by itself. MQTT is the default output: it is on, and only
needs the host of your broker. A **KNX** bus, **Azure IoT Hub** and **UDP** are optional outputs,
off by default. It also serves a read-only **web dashboard** (on by default) that shows every DSMR
value live.

Coming from 2.x? The MQTT output changed completely in 3.0.0: see [Upgrading from 2.x](#upgrading-from-2x).

The codebase follows a Domain-Driven Design / Clean Architecture layout: a rich domain model
decoupled from the parsing library, an application layer of use cases and ports, an infrastructure
layer of adapters, and a thin host. Readings are dispatched to the sinks as a domain event via
[MediatR](https://github.com/jbogard/MediatR).

## Solution layout

```
DsmrHub.slnx
├─ DsmrHub.Domain          Entities, value objects, domain events. No external dependencies
│                          (except MediatR.Contracts for the notification marker).
├─ DsmrHub.Application     Ports (ITelegramParser, IMeterReadingSource, ISourceStatusProvider,
│                          IOutputStatusProvider) and the TelegramIngestionService use case. Depends
│                          only on Domain + MediatR.
├─ DsmrHub.Infrastructure  Adapters: in-house DSMR/e-MUCS P1 parser, serial + simulator sources, and one
│                          MediatR notification handler per sink (MQTT, KNX, IoT Hub, UDP) plus the
│                          dashboard snapshot handler.
├─ DsmrHub                 Web host (composition root): wiring, configuration, Worker, and the
│                          dashboard endpoints (static page, Server-Sent Events, source and output
│                          status).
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
per-phase voltage/current/power, gas, water, every M-Bus channel, the long power-failure log, the
monthly max-demand history, and the e-MUCS 2.x objects (EAN codes, grid configuration, virtual
relays). Any value missing from the telegram (or that could not be parsed) simply
renders blank ("—").

The dashboard's `MeterReadingDashboardHandler` projects each reading to a `DashboardSnapshot` and
pushes it as JSON over **Server-Sent Events** (`/events`); the page updates on every telegram with no
polling. When `DashboardOptions:Enabled` is `false`, no HTTP port is bound and the host behaves like a
plain worker.

The header has one pill for the source and one for every output that is switched on. An output that
is switched off is not shown at all. A pill is normal, with a green dot, when its connection is up,
and greyed out when it is not; either way it says which in a word:

| Pill | Normal | Greyed out |
|---|---|---|
| **Serial** (the P1 port; **Simulator** with `UseSimulator`) | **connected**: the serial port is open | **not connected**: the port could not be opened, or was closed to be opened again |
| **MQTT** | **connected** to the broker | **connecting…**, or **not configured** (no broker host is set, or an option is wrong) |
| **KNX** | **connected**: the tunnel to the IP interface is up | **connecting…**, or **not configured** (no host is set) |
| **UDP** | **on** (UDP has no connection to be up or down) | **not configured** (no host is set) |
| **IoT Hub** (shown when at least one device is enabled) | **connected**: every enabled device is provisioned and its last send worked | **connecting…** |

Good to know when a pill is grey:

- **Serial** says that the hub holds the port, not that telegrams arrive. With a meter that sends
  nothing the port is closed after `ReceiveTimeout` (10 s) and opened again 5 s later, so the pill
  alternates; the time next to the pills ("updated …") is when the last telegram came.
- **KNX** opens its tunnel when it has the first value to write, and **IoT Hub** provisions its
  devices on the first telegram: both are "connecting…" until a telegram has come in.

The tooltip of an output has its host and port; MQTT's also has the time of the last state publish.
The page asks `GET /api/status` every 3 s for all of this, so the pills follow within a few seconds
also while the meter is silent; when the hub itself does not answer, every pill is grey and says
**unknown**. The response lists the source and every output, also the ones that are switched off
(`"enabled": false`), in the order of the pills. It carries an output's host and port, never a user
name, a password, a key, a device id or the path of the serial device:

```json
{ "source": { "name": "Serial", "connected": true },
  "outputs": [
    { "name": "mqtt", "state": "connected", "enabled": true, "connected": true,
      "host": "mqtt.example.lan", "port": 8883, "lastPublish": "2026-12-22T19:40:20+00:00", "label": "MQTT" },
    { "name": "knx", "state": "connecting", "enabled": true, "connected": false,
      "host": "knx.example.lan", "port": 3671, "lastPublish": null, "label": "KNX" },
    { "name": "udp", "state": "disabled", "enabled": false, "connected": false,
      "host": null, "port": null, "lastPublish": null, "label": "UDP" },
    { "name": "iothub", "state": "disabled", "enabled": false, "connected": false,
      "host": null, "port": null, "lastPublish": null, "label": "IoT Hub" } ] }
```

`state` is one of `disabled`, `not_configured`, `connecting`, `connected` and, for UDP, `on`.

## Domain model

`MeterReading` is the aggregate root. Measurements are unit-aware value objects that validate their
own invariants: `EnergyValue` (kWh), `PowerValue` (kW, with a `Watts` helper), `VoltageValue` (V),
`CurrentValue` (A), `GasVolume` / `WaterVolume` (m3). Per-phase data (incl. voltage sags/swells) is
grouped in `ElectricityPhase`; electricity, gas and water measurements live in `ElectricityReading` /
`GasReading` / `WaterReading`, and every M-Bus channel (1 to 8) is also preserved verbatim in
`MBusDevices`. `ElectricityReading` additionally captures the Fluvius e-MUCS extras: power-failure
counts and log, breaker state, limiter/fuse thresholds, the monthly max-demand history, and from
e-MUCS 2.x the grid configuration and the virtual relays; the EAN codes of the electricity, gas and
water connections are on `MeterReading`, `GasReading` and `WaterReading`. A raw telegram is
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
monthly max-demand history, power-failure counts and event log, breaker/limiter/fuse info, EAN codes,
grid configuration and virtual relays, and both gas and water M-Bus devices. It flows through the same pipeline to every sink and the dashboard, so no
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
when running there.

### Health check

The image has a Docker health check, so `docker ps` and tools such as Dockhand or Portainer show the
container as *healthy* or *unhealthy*. Every 30 s it runs the hub's own probe
(`dotnet DsmrHub.dll --healthcheck`), which asks `GET /health` on the dashboard port: 200 `healthy`,
or 503 with the name of the loop that stalled.

- **Healthy** means that the hub answers and that the loop that reads the meter's port moved in the last 2 minutes (or three
  times its normal pause, if that is longer).
- **Something that is offline does not make the hub unhealthy.** The dashboard shows that. It is on
  purpose: a reverse proxy such as Traefik does not route to an unhealthy container, and the
  dashboard would be gone just when you need it.
- With `DashboardOptions__Enabled=false` there is no port to ask, and the check always passes.
- Docker only reports the state; it does not restart an unhealthy container by itself.

## Releases

The **Docker Publish** workflow (`.github/workflows/docker-publish.yml`) builds the image and
pushes it to `ghcr.io/thomasgodon/dsmrhub`:

| Trigger                                   | Tags published                              |
|-------------------------------------------|---------------------------------------------|
| Every commit on `main`                    | `unstable`                                  |
| A release, i.e. a pushed `vX.Y.Z` tag     | full version, `major.minor`, `major`, and `latest` |

`latest` therefore always points at the newest release; use `unstable` to run the current
state of `main`. Pin the major version (`ghcr.io/thomasgodon/dsmrhub:3`) to get fixes and features
without breaking changes. Create a release from the GitHub UI (with a new `vX.Y.Z` tag) or push the
tag:

```pwsh
git tag v3.0.0
git push origin v3.0.0
```

The workflow passes the version to the image build (`--build-arg HUB_VERSION=…`, see the `Dockerfile`),
and the hub reports it to Home Assistant in MQTT discovery: `3.0.0` for tag `v3.0.0`, `unstable` for
a build of `main`, `0.0.0-dev` for a local build.

The **Integration Tests** workflow (`.github/workflows/integration-tests.yml`) restores, builds
and runs `dotnet test` against `DsmrHub.slnx`, with test results uploaded as an artifact. It runs
on PRs to `main`, and Docker Publish calls it first on every push to `main` and every release
tag: the image is only built and pushed when the tests pass.

## Configuration

All configuration lives in `DsmrHub/appsettings.json`. MQTT is on by default and waits for the host
of your broker; KNX, UDP and Azure IoT Hub are off by default. A sink whose section is missing
altogether has its defaults: MQTT on without a broker (one warning at start, nothing else), the
others off.

| Section            | Purpose                                                               |
|--------------------|-----------------------------------------------------------------------|
| `DsmrOptions`   | Serial port (`ComPort`, `BaudRate`, `Parity`, `StopBits`, `DataBits`, `ReceiveTimeout`) and simulator (`UseSimulator`, `SimulationRateInSeconds`). |
| `DashboardOptions` | `Enabled` (bind the web dashboard, default `true`) and `Port` (default `8080`). |
| `MqttOptions`   | Client connection to your MQTT broker and Home Assistant discovery. See [MQTT and Home Assistant](#mqtt-and-home-assistant) for every option. |
| `UdpOptions`    | `Enabled`, `Host`. Values are broadcast to fixed ports 10000–10033.      |
| `IotHubOptions` | `IotDevices[]` — DPS-provisioned devices (`IdScope`, `DeviceId`, keys, `ProvisioningUri`, `SendInterval`). The reading is sent as JSON. |
| `KnxOptions`    | `Enabled`, `Host`, `Port`, optional `IndividualAddress` (e.g. `"1.1.1"`; leave empty to use the address the IP interface assigns to the tunnel), and `GroupAddressMapping` (capability → KNX group address). |

### Sink notes

- **MQTT** connects as a client to your broker; topics, options and the Home Assistant side are in
  [MQTT and Home Assistant](#mqtt-and-home-assistant). `MqttPublisher` (a hosted service) owns the
  connection: the handler only hands over the latest reading, so a slow, dead or wrongly configured
  broker never delays the serial ingestion or another sink. A failed connect is retried after 1, 2,
  4, 8, 16 and then every 30 s, with one log line per state change. A missing `Host` logs one
  warning (set the host, or `MqttOptions__Enabled=false` when you do not use MQTT); an invalid
  `TopicPrefix` or an unreadable CA file logs one error. In each case MQTT stays off and the rest of
  the hub keeps running.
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

## MQTT and Home Assistant

The hub connects to **your** MQTT broker (for example Mosquitto) as a client, publishes the meter as
one retained JSON message, and announces it to Home Assistant. With the MQTT integration set up in
Home Assistant against the same broker, a device **DSMR meter** appears by itself, with units, device
classes and state classes, so the energy dashboard and long-term statistics work without any YAML.

MQTT is the hub's default output: it is on, and the only thing it needs is `MqttOptions__Host`.
Until that is set the hub logs one warning at start and runs without MQTT; set
`MqttOptions__Enabled=false` when you do not use it.

Requires **Home Assistant 2024.11 or newer** (device-based MQTT discovery). Other MQTT clients need
nothing special: the topics below are plain MQTT.

### Topics

`P` is `TopicPrefix` (default `dsmrhub`), `D` is `DiscoveryPrefix` (default `homeassistant`).

| Topic | Payload | QoS | Retained |
|---|---|---|---|
| `P/status` | `online` / `offline`: the hub itself. `offline` is also the last will, so the broker reports a hub that died | 1 | yes |
| `P/meter/availability` | `online` while the meter delivers telegrams, `offline` when none was parsed for 10 s (and from start-up until the first one) | 1 | yes |
| `P/meter/state` | one flat JSON object with every value | 0 | yes |
| `P/meter/history` | one JSON object with the meter's two lists: the long power-failure log and the monthly peak history | 1 | yes |
| `D/device/P_meter/config` | the Home Assistant discovery message | 1 | no |

The hub subscribes to one topic only: `D/status`, Home Assistant's birth message.

The state is published when it differs from the last one sent, at most once per
`MinPublishInterval` and at least once per `HeartbeatInterval`. `telegram_timestamp` differs in
every telegram by nature and does not count as a difference: it travels along with the next state
that is published. While the meter is offline nothing is published to the state or the history
topic: the retained messages keep the last values and Home Assistant shows the entities as
`unavailable`.

The history is published when it differs from the last one sent (once a month, or after a power
failure) and after every connect and every discovery message. It has no heartbeat. A meter that
delivers neither list gets no history topic.

### State

```json
{
  "energy_delivered_tariff1": 3457.591,
  "energy_delivered_tariff2": 4282.456,
  "electricity_tariff": "tariff1",
  "power_delivered": 524,
  "power_returned": 0,
  "voltage_l1": 231.6,
  "current_l1": 2.72,
  "voltage_l2": null,
  "gas_delivered": 4761.307,
  "water_delivered": null
}
```

(shortened). The object always has all 57 keys. **`null` means the meter does not deliver that
value**; it is never replaced by `0`. Numbers are exact decimals without trailing zeros. Everything
the hub reads from a telegram is in the state, except the two lists, which are on the history topic.

| Key | Unit | Meaning | In Home Assistant |
|---|---|---|---|
| `energy_delivered_tariff1`, `energy_delivered_tariff2` | kWh | energy taken from the grid, per tariff register | on |
| `energy_returned_tariff1`, `energy_returned_tariff2` | kWh | energy fed into the grid, per tariff register | on |
| `electricity_tariff` | | active tariff: `tariff1` or `tariff2` | on |
| `electricity_tariff_code` | | the same as a number: `1` or `2` | off, diagnostic |
| `power_delivered`, `power_returned` | W | power taken from / fed into the grid right now | on |
| `power_delivered_current_avg` | W | average demand of the running quarter hour | on |
| `power_delivered_max_running_month` | W | highest quarter-hour demand of this month | on |
| `power_delivered_max_running_month_timestamp` | | when that peak occurred (ISO 8601 with offset) | on |
| `voltage_l1`, `voltage_l2`, `voltage_l3` | V | voltage per phase | on |
| `current_l1`, `current_l2`, `current_l3` | A | current per phase | on |
| `power_delivered_l1`, `_l2`, `_l3` | W | power taken from the grid per phase | off |
| `power_returned_l1`, `_l2`, `_l3` | W | power fed into the grid per phase | off |
| `gas_delivered` | m³ | gas meter reading | on |
| `gas_valve_open` | | `true` when the gas valve is open (a binary sensor) | off, diagnostic |
| `water_delivered` | m³ | water meter reading | on |
| `voltage_sags_l1`, `_l2`, `_l3` | | number of voltage sags per phase | off, diagnostic |
| `voltage_swells_l1`, `_l2`, `_l3` | | number of voltage swells per phase | off, diagnostic |
| `power_failures_count`, `long_power_failures_count` | | number of (long) power failures | off, diagnostic |
| `breaker_state` | | `disconnected`, `connected` or `ready_for_reconnection` | off, diagnostic |
| `breaker_state_code` | | the same as a number: `0`, `1` or `2` | off, diagnostic |
| `limiter_threshold` | W | power at which the limiter trips | off, diagnostic |
| `fuse_threshold` | A | current at which the fuse trips | off, diagnostic |
| `power_delivered_max_last_month` | W | peak demand of the last closed month: the newest entry of the peak history. In Home Assistant the whole history is its `months` attribute | on |
| `last_long_power_failure_timestamp` | | when power came back after the most recent long power failure (ISO 8601 with offset): the newest entry of the failure log. In Home Assistant the whole log is its `events` attribute | off, diagnostic |
| `grid_configuration` | | grid of a three-phase meter, as delivered: `230` = 3×230 V, `400` = 3N400 V | off, diagnostic |
| `virtual_relay1_connected` … `virtual_relay4_connected` | | `true` when that virtual relay is connected (binary sensors) | off, diagnostic |
| `gas_delivered_timestamp`, `water_delivered_timestamp` | | when the gas / water meter last passed its reading to the electricity meter (ISO 8601 with offset) | off |
| `gas_equipment_id`, `water_equipment_id` | | serial number of the gas / water meter | off, diagnostic |
| `gas_ean`, `water_ean` | | EAN code of the gas / water connection | off, diagnostic |
| `identification` | | the telegram's first line, for example `/FLU5\253770234_A` | off, diagnostic |
| `electricity_equipment_id` | | serial number of the electricity meter | off, diagnostic |
| `electricity_ean` | | EAN code of the electricity connection | off, diagnostic |
| `dsmr_version` | | protocol version as delivered, for example `50217` (DSMR 5.0.2, e-MUCS 1.7) | off, diagnostic |
| `text_message` | | the meter's text message; `null` when there is none. Home Assistant shows the first 255 characters | off, diagnostic |
| `telegram_timestamp` | | the meter's own clock in the telegram (ISO 8601 with offset) | off, diagnostic |

Which tariff is day or night differs per country, so the hub names them `tariff1` and `tariff2`.
The keys from `power_delivered_max_last_month` on were added in 3.1.0. `grid_configuration`, the
virtual relays and the EAN codes exist only on meters that speak e-MUCS 2.x (`dsmr_version` 5022x);
on other meters they are `null` and get no entity.

`telegram_timestamp` changes every second. Enabled in Home Assistant it is recorded with every
state the hub publishes, which is why it is off by default.

### History

```json
{
  "power_failure_log": [
    { "end": "2023-12-20T11:40:23+01:00", "duration": 3540 }
  ],
  "max_demand_history": [
    { "period_end": "2026-12-01T00:00:00+01:00", "peak_timestamp": "2026-11-17T18:15:00+01:00", "peak": 4329 }
  ]
}
```

| Field | Unit | Meaning |
|---|---|---|
| `power_failure_log[].end` | | when power came back (ISO 8601 with offset) |
| `power_failure_log[].duration` | s | how long the failure lasted |
| `max_demand_history[].period_end` | | when the meter closed that month: the first instant of the next one |
| `max_demand_history[].peak_timestamp` | | end of the quarter hour with the highest average demand of that month |
| `max_demand_history[].peak` | W | that demand |

The entries are in the order the meter delivers them, which differs per meter: do not rely on the
first or the last one being the newest; the state has the newest of each. A list the meter does not
deliver is `null`, a list without entries is `[]`. Months the meter lists but has not filled yet
(their peak timestamp is not a date) are left out.

### Entities in Home Assistant

- One device, **DSMR meter**, with the meter's identification as model and its serial number. A
  second hub gives a second device with the same name: rename one in Home Assistant.
- An entity is created only for a value the meter has actually delivered since the hub started: no
  gas entities without a gas meter, no L2 and L3 entities on a single-phase meter. When a value
  shows up later, its entity is added then.
- The entities marked "off" above are created disabled. To use one: **Settings → Devices &
  services → MQTT → DSMR meter**, open the entity under "entities not shown", and enable it in its
  settings.
- A value that was delivered before and is `null` now shows as `unknown`.
- **Peak demand last month** and **Last long power failure** carry the whole list from the history
  topic as an attribute (`months`, `events`), for a template or a table card.
- The hub never removes an entity itself. What Home Assistant does with an entity that is no longer
  announced (for example after a gas meter was taken away and the hub restarted) depends on its
  version: older versions keep it until you delete it, newer ones remove it.
- Unique ids are `<TopicPrefix>_meter_<key>`. Entity ids are chosen by Home Assistant and are yours
  to rename.
- Discovery is sent once the first telegram is in, after every reconnect, when a value shows up for
  the first time, and 1 to 5 s after Home Assistant's birth message, so a restarted Home Assistant
  gets the device back within seconds. It is not retained, so nothing lingers on the broker when you
  stop using the hub.

### Options

Environment variables as used with Docker; in `appsettings.json` they are the keys of `MqttOptions`.

| Environment variable | Default | Notes |
|---|---|---|
| `MqttOptions__Enabled` | `true` | `false`: no MQTT at all. The default was `false` up to and including 3.1.0 |
| `MqttOptions__Host` | none | the one option MQTT needs. Without it the hub logs one warning and runs without MQTT |
| `MqttOptions__Port` | `1883`, or `8883` when `UseTls` is on | the **broker's** port |
| `MqttOptions__Username`, `MqttOptions__Password` | none | never logged, never shown on the dashboard |
| `MqttOptions__UseTls` | `false` | the broker's certificate is always checked (chain and host name) |
| `MqttOptions__CaCertificatePath` | none | path inside the container to a PEM file with the private CA (or the self-signed broker certificate) to trust |
| `MqttOptions__AllowUntrustedCertificates` | `false` | last resort: encrypts, but no longer proves who the broker is |
| `MqttOptions__ClientId` | the topic prefix | must be unique on the broker |
| `MqttOptions__TopicPrefix` | `dsmrhub` | also the first part of the device id; letters, digits, `_` and `-` |
| `MqttOptions__DiscoveryEnabled` | `true` | `false`: no discovery message and no subscription |
| `MqttOptions__DiscoveryPrefix` | `homeassistant` | must match the prefix set in Home Assistant's MQTT integration |
| `MqttOptions__MinPublishInterval` | `00:00:01` | raise it to publish the state less often |
| `MqttOptions__HeartbeatInterval` | `00:01:00` | |

> **A simulator or a test instance needs its own names.** Two hubs with the same `ClientId` throw
> each other off the broker, and a simulator publishing under the default prefix writes made-up
> values into the real entities and the energy dashboard. Give every instance that is not the real
> meter its own prefix and client id:
>
> ```yaml
>       MqttOptions__TopicPrefix: "dsmrhub_test"
>       MqttOptions__ClientId: "dsmrhub_test"
> ```
>
> The hub logs a warning at start when the simulator runs with the default prefix.

### Layout A: the broker runs on the same host

Plain MQTT; the traffic never leaves the machine. The broker publishes its port on the host and the
hub reaches the host through `host.docker.internal`.

```yaml
services:
  dsmrhub:
    image: ghcr.io/thomasgodon/dsmrhub:3
    container_name: dsmrhub
    restart: unless-stopped
    devices:
      - "/dev/ttyUSB0:/dev/ttyUSB0"
    ports:
      - "8080:8080" # web dashboard
    extra_hosts:
      - "host.docker.internal:host-gateway"
    environment:
      DsmrOptions__ComPort: "/dev/ttyUSB0"

      MqttOptions__Enabled: "true"
      MqttOptions__Host: "host.docker.internal"
      MqttOptions__Username: "dsmrhub"
      MqttOptions__Password: "${DSMRHUB_MQTT_PASSWORD}"
```

Inside a container `localhost` is the container itself, so it only works with `network_mode: host`.
When hub and broker are services of one compose project, the service name works too
(`MqttOptions__Host: "mosquitto"`).

### Layout B: the broker runs elsewhere

TLS; port `8883` unless set otherwise. The broker has a certificate itself or sits behind a
TLS-terminating reverse proxy.

```yaml
services:
  dsmrhub:
    image: ghcr.io/thomasgodon/dsmrhub:3
    container_name: dsmrhub
    restart: unless-stopped
    devices:
      - "/dev/ttyUSB0:/dev/ttyUSB0"
    ports:
      - "8080:8080" # web dashboard
    environment:
      DsmrOptions__ComPort: "/dev/ttyUSB0"

      MqttOptions__Enabled: "true"
      MqttOptions__Host: "mqtt.example.lan"
      MqttOptions__UseTls: "true"
      MqttOptions__Username: "dsmrhub"
      MqttOptions__Password: "${DSMRHUB_MQTT_PASSWORD}"
```

A broker certificate from **your own CA** (or a self-signed one): mount the CA certificate and point
at it. The chain and the host name are still checked.

```yaml
    environment:
      MqttOptions__CaCertificatePath: "/certs/ca.crt"
    volumes:
      - "./ca.crt:/certs/ca.crt:ro"
```

`MqttOptions__Host` must be a name (or address) that is in the broker's certificate.

### Passwords and encryption

- **A password sent over plain MQTT to another machine can be read by anyone on that network.** The
  hub logs a warning at start when `Password` is set, `UseTls` is off and `Host` is not the hub's own
  machine (`localhost`, a loopback address or `host.docker.internal`). Use layout B.
- The warning also shows for a compose service name such as `mosquitto`: the hub cannot tell it from
  another machine on the LAN. When that broker runs in the same compose project on the same host, the
  traffic stays on that host and the warning can be ignored.
- `AllowUntrustedCertificates` is a last resort. The connection is encrypted, but anyone who can
  answer on that address is accepted as the broker and receives the password. Prefer
  `CaCertificatePath`; the hub warns at start while the option is on.

### Mosquitto ACL

The hub only publishes under its own prefix, publishes its one discovery topic, and reads Home
Assistant's birth message:

```
user dsmrhub
topic write dsmrhub/#
topic write homeassistant/device/dsmrhub_meter/config
topic read homeassistant/status
```

With another `TopicPrefix` or `DiscoveryPrefix` the three lines change accordingly. A broker does
not tell a client that an ACL refused a publish, so a wrong ACL shows only as "nothing arrives in
Home Assistant" while the dashboard says **MQTT connected**.

### What stays the same between releases

Topic names, JSON keys (of the state and of the history), the option values of `electricity_tariff`
and `breaker_state`, units and unique ids change only in a new **major** version. New keys may be
added in a minor version; they are added after the existing ones.
Whether an entity is enabled by default may change in a minor version too; Home Assistant applies
that to new entities only.

### Coming from the KNX output

1. Set `MqttOptions__Host` (MQTT is on by default) next to KNX. Both outputs then send the same
   readings.
2. Compare the new Home Assistant entities with the KNX ones for a day.
3. Point dashboards and automations at the new entities, then set `KnxOptions__Enabled` to `false`.

The MQTT keys are the KNX capability names in `snake_case` (`PowerDeliveredL1` →
`power_delivered_l1`, `EnergyDeliveredTariff1` → `energy_delivered_tariff1`), with two exceptions and
a few differences in behaviour:

| | KNX output | MQTT output |
|---|---|---|
| `ElectricityTariff` | 1 bit, on = tariff 1; nothing is sent while the tariff is unknown | `electricity_tariff` as text (`tariff1`, `tariff2`) and `electricity_tariff_code` (`1`, `2`); `null` while unknown. No binary value |
| `GasValvePosition` | 1 bit, on = position 1 | `gas_valve_open`, a boolean; the entity is diagnostic and off by default |
| Number encoding | 4-byte float | exact decimal. Large counters can differ in the last digit |
| Units | W, kWh, A, V, m³, declared in the receiver | the same units, declared by the hub |
| When a value is sent | each value on its own, when it changed; read requests are answered | all values in one message when any changed, at most once per second, at least once per minute |
| Meter or hub stops | the receiver keeps the last value | the entities become `unavailable` after 10 s |
| A value the meter does not deliver | never sent | `null` in the state, no entity |
| Extra values | none | everything else the telegram carries: water, voltage sags and swells, power-failure counts and log, breaker state, limiter and fuse thresholds, time of the monthly peak and the peak history, serial numbers, EAN codes, identification, protocol version, text message, telegram timestamp, grid configuration, virtual relays |

## Upgrading from 2.x

3.0.0 replaces the MQTT output. Nothing else changed: the KNX, UDP and IoT Hub outputs and their
options, the dashboard, and the serial and simulator options are as they were.

| Area | 2.x | 3.0.0 |
|---|---|---|
| Broker | the hub runs its own on `MqttOptions:Port` | the hub is a client; you bring the broker |
| `MqttOptions:Host` | did not exist | required |
| `MqttOptions:Port` | listen port of the embedded broker | port of your broker |
| `MqttOptions:Username`, `Password` | the credentials clients had to present to the hub | the credentials the hub presents to your broker |
| Topics | `dsmr/<group>/<value>`, one per value, plain text, not retained | `dsmrhub/status`, `dsmrhub/meter/availability`, `dsmrhub/meter/state` (JSON, retained) |
| Power | kW | W |
| Tariff | `dsmr/electricity/tariff`: `0`, `1`, `2` | `electricity_tariff`: `"tariff1"`, `"tariff2"`, `null`; `electricity_tariff_code`: `1`, `2`, `null` |
| Gas valve | `dsmr/gas/valve-position`: the raw integer | `gas_valve_open`: `true`, `false`, `null` |
| Identity | `dsmr/identification`, `dsmr/electricity/equipment-id`, `dsmr/gas/equipment-id`, `dsmr/dsmr-version`, `dsmr/timestamp` | identification and electricity serial are in the discovery device information; since 3.1.0 all five are also state keys: `identification`, `electricity_equipment_id`, `gas_equipment_id`, `dsmr_version`, `telegram_timestamp` |

Old topic to new key: `dsmr/electricity/energy-delivered-tariff1` → `energy_delivered_tariff1` (same
for the other three registers); `dsmr/electricity/power-delivered` → `power_delivered`;
`dsmr/electricity/power-delivered-current-avg` → `power_delivered_current_avg`;
`dsmr/electricity/power-delivered-max-running-month` → `power_delivered_max_running_month`;
`dsmr/electricity/l1/voltage` → `voltage_l1`, `…/l1/current` → `current_l1`, `…/l1/power-delivered` →
`power_delivered_l1` (same for L2, L3 and returned); `dsmr/gas/delivered` → `gas_delivered`.

What to do:

- **You used only KNX, UDP or IoT Hub:** nothing. MQTT stays off.
- **You used the embedded broker:** run a broker (for example Mosquitto), set `MqttOptions__Host` and
  the credentials of a user on it, and move subscribers to the new topics and units above. Remove any
  port mapping for 1883 on the hub's container.
- **You want Home Assistant:** add the MQTT integration in Home Assistant, pointing at the same
  broker. The device appears by itself.

## Known warnings

The Azure IoT Hub 1.x client (and KNX SDK) pull in transitive packages flagged by NuGet audit
(`log4net`, `System.Drawing.Common`, `System.Security.Cryptography.Xml`). These are build-time
`NU1902/NU1904` warnings only. Moving to the Azure IoT 2.x client (a separate API migration) would
retire them.

> **MediatR licensing:** MediatR is commercially licensed for production use above its revenue
> threshold. Review the license before deploying commercially.
