# Telemetry

The server can export traces and metrics over OpenTelemetry (OTLP). It is **off by default**: with no setting, no
data leaves the process. You do not need it to use the tools. It is for a developer or admin who measures the server
over days or across users (ex. how long a tool takes, and how often it fails). For a problem in one session, read the
logs (`Docs/Setup-and-Usage-Guide.md`, "Logs").

The decisions are in `Docs/Architecture.md`, "Telemetry is optional, and goes through a Collector", and the
measurements in `Docs/Research/OpenTelemetry-Findings.md`.

**The server only sends data. It stores nothing.** A program must receive the data to show or keep it:

| Backend | What you get | Kept |
| --- | --- | --- |
| None | Nothing | No |
| An OTLP viewer, ex. the Aspire dashboard | A live look at traces and metrics | Often in memory only |
| The stack in `Tools/Telemetry` (Collector, Prometheus, Tempo, Grafana) | The "TylerWarner Inventor MCP" dashboard, and a trace for each call | 90 days, on disk |

```mermaid
graph LR
    Server["MCP server<br/>(one for each client)"] -->|"OTLP push"| Collector
    Collector -->|"traces"| Tempo
    Collector -->|"metrics (OTLP)"| Prometheus
    Tempo --> Grafana
    Prometheus --> Grafana
```

Telemetry does not replace or change the logs. With telemetry on, each line of `server-<date>.log` written during a
tool call ends with the trace ID, so a line leads to its trace in Tempo. The logs can hold paths, code and dialog
text, and stay on this machine. Telemetry has fixed tags only (see "What is sent").

## Turn it on and off

Set the standard OpenTelemetry variables in the `env` of the server's entry in each MCP client
(`Docs/Connecting-Clients.md`), then reconnect the client. Only the endpoint is needed.

```json
"env": {
	"DOTNET_NOLOGO": "1",
	"DOTNET_CLI_TELEMETRY_OPTOUT": "1",
	"OTEL_EXPORTER_OTLP_ENDPOINT": "http://127.0.0.1:4317"
}
```

| Variable | Default | What it does |
| --- | --- | --- |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Not set | **The on switch.** The address that receives the data. Not set or empty: telemetry is off. |
| `OTEL_SDK_DISABLED` | Not set | `true` turns telemetry off, also with an endpoint. |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | `grpc` | `grpc` (port 4317 of the Collector) or `http/protobuf` (port 4318). |
| `OTEL_EXPORTER_OTLP_TIMEOUT` | 500 ms, set by the server | The time one export can take. With the SDK default of 10 s and no backend, the server took 6 to 15 s to end. |
| `OTEL_METRIC_EXPORT_INTERVAL` | 10000 ms, set by the server | The time between metric exports. A client can end the server with no warning, and the data since the last export is lost. |
| `OTEL_RESOURCE_ATTRIBUTES` | Not set | Your own resource attributes (ex. a team name). The Collector removes them. |

- The server does not read the variables for one signal (ex. `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT`).
- Write `127.0.0.1`, not `localhost`. The programs listen on IPv4 only.
- In Claude Code, remove the entry and add it again with the new `env`.
- The server log says "Telemetry on, endpoint ..." or "Telemetry off." at start.

## What is sent

Two guards remove each other value. The server removes each span tag that is not on its allowlist
(`Source/TylerWarner.InventorMcp.Server/Telemetry/TelemetryTags.cs`), and each metric keeps only the allowed tags. The Collector
applies the same list again. A unit test fails when the two lists differ.

| Kind | Keys |
| --- | --- |
| Resource | `service.name` (`TylerWarner.InventorMcp.Server`), `service.version`, `service.instance.id` (one for each server process), `telemetry.sdk.*` |
| The server's tags | `gen_ai.tool.name`, `inventor.outcome`, `error.type`, `inventor.release`, `inventor.release.selection`, `inventor.client.name`, `inventor.bridge.operation`, `inventor.skill.name`, `inventor.dialog.type`, `inventor.dialog.action`, `inventor.health.status` |
| The MCP library's tags | `gen_ai.operation.name`, `mcp.method.name`, `mcp.protocol.version`, `network.transport`, `rpc.response.status_code`, `jsonrpc.protocol.version`, and on spans only `mcp.session.id` and `jsonrpc.request.id` |

| Tag | Values |
| --- | --- |
| `inventor.outcome` | `ok`, `bridge-error` (the bridge or Inventor failed), `code-failed` (a snippet threw or did not compile), `tool-error` (the tool refused the call, ex. `invalid-arguments`), `exception` |
| `error.type` | A bridge error code (ex. `inventor-not-running`), a tool error code (ex. `invalid-arguments`), a .NET or Inventor exception type, `compilation-error`, `tool_error`, or `other` |
| `inventor.release` | `2025`, `2026`, `2027`, or `none` with no connection |
| `inventor.client.name` | The client name and version from `initialize` (ex. `claude-code 2.1.312`), cut to 64 characters |
| `inventor.skill.name` | A skill name from the catalog, never the argument of the call or the URI of the read |
| `inventor.dialog.type` | A dialog type of the catalog (ex. `iLogicError`), or `none` |
| `inventor.dialog.action` | `clicked`, `closed-elsewhere`, `click-failed`, `needs-person` |
| `inventor.health.status` | A health status from the add-in (ex. `DriverLost`, `InError`), or `other` |

Never sent:

| Value | Why |
| --- | --- |
| Snippet text, iLogic rule text, tool arguments and results | They can hold client names, paths and parameter values. |
| File names, document names, paths, `mcp.resource.uri` | Client data and user paths. |
| Dialog titles and text | A rule or an add-in writes any text. |
| Exception messages, and the span status text | They can hold a path. |
| An exception type that a snippet or a plugin declares | Its name can hold client data. It is sent as `other`. |
| A tool, method or prompt name that the server does not have | The client writes it. The span is named from known values (ex. `tools/call other`). |
| Machine name, user name, `host.*`, `process.*` | The server adds no host or process resource detector. |
| Logs | A log line can hold a dialog text or a path. |

The server sends only to the endpoint that you set. Each program of the stack listens on `127.0.0.1` only.

## Install the programs

Step A runs the programs by hand. Download each one into its own folder under
`%LOCALAPPDATA%\TylerWarner\InventorMcp\Telemetry\programs`, and compare each file with the published checksum. Extract a
`.tar.gz` with `tar -xzf <file> -C <folder>`. No program needs administrator rights or runs as a service.

| Program | Version tested | Download | Executable |
| --- | --- | --- | --- |
| OpenTelemetry Collector, contrib build | 0.164.0 | `otelcol-contrib_<version>_windows_amd64.tar.gz` from github.com/open-telemetry/opentelemetry-collector-releases/releases | `otelcol-contrib.exe` |
| Prometheus | 3.15.1 | `prometheus-<version>.windows-amd64.zip` from github.com/prometheus/prometheus/releases | `prometheus.exe` |
| Tempo | 3.1.1 | `tempo_<version>_windows_amd64.tar.gz` from github.com/grafana/tempo/releases | `tempo.exe` |
| Grafana OSS | 13.3.0 | `grafana-<version>.windows-amd64.zip` from grafana.com/grafana/download?platform=windows (about 500 MB) | `bin\grafana.exe` |

## Step A: the stack, started by hand

```powershell
.\Tools\Telemetry\powershell\Start-TelemetryStack.ps1
```

Then set `OTEL_EXPORTER_OTLP_ENDPOINT` to `http://127.0.0.1:4317` in the client entry, and reconnect.
`Stop-TelemetryStack.ps1` in the same folder stops all four programs. A program that already runs is not started again.

| Program | Port | Use |
| --- | --- | --- |
| Collector | 4317 (gRPC), 4318 (HTTP) | OTLP from the servers |
| Tempo | 4417 | OTLP gRPC from the Collector |
| Tempo | 3200, 9095 | API for Grafana, and Tempo's own gRPC |
| Prometheus | 9090 | UI and API, and OTLP HTTP from the Collector (`/api/v1/otlp`) |
| Grafana | 3000 | UI, with no login |

To change a port, change it in `powershell/otel-collector.yaml`, `powershell/tempo.yaml` or `Start-TelemetryStack.ps1`,
and in the files that send to it.

| Data | Folder, under `%LOCALAPPDATA%\TylerWarner\InventorMcp\Telemetry\` | Kept |
| --- | --- | --- |
| Prometheus | `prometheus` | 90 days |
| Tempo | `tempo` | 90 days |
| Grafana | `grafana` | Its settings only |
| Program logs | `logs` | Replaced at each start |

Prometheus needs `--web.enable-otlp-receiver` and the features `created-timestamp-zero-ingestion` and
`promql-extended-range-selectors`, which the script and Compose give. The connection panel counts a server for 1
minute after its last export, so an `OTEL_METRIC_EXPORT_INTERVAL` above 60000 shows gaps.

## Step B: Docker

The same stack in containers, with exact image versions and the data in named volumes. Install Docker Desktop
(`winget install Docker.DockerDesktop`), start it once to set up WSL 2, then:

```
cd Tools\Telemetry\docker
docker compose up -d --wait
```

Then set `OTEL_EXPORTER_OTLP_ENDPOINT` to `http://127.0.0.1:4317` in the client entry, and reconnect.

| Task | Command, in `Tools\Telemetry\docker` |
| --- | --- |
| Status | `docker compose ps` |
| Stop, keep the data | `docker compose down` |
| Stop, delete the data | `docker compose down -v` |

- Docker Desktop is free for personal use and small companies. A larger company needs a paid subscription.
- Run Step A or Step B, not both. They use the same ports. Only 4317, 4318, 9090 and 3000 are published, on `127.0.0.1`.
- A new count shows in Prometheus within 10 s. A new trace shows in Tempo search after about 20 s.
- Grafana logs errors for `provisioning/plugins` and `provisioning/alerting`, and Tempo logs `no jobs found`. Both
	are harmless.

## Test the stack

`Tools/Telemetry/docker/Test-TelemetryStack.ps1` tests Step B end to end in about 1 minute. It needs Docker and a
built server, not Inventor.

```powershell
dotnet build Source/TylerWarner.InventorMcp.Server -c Release
.\Tools\Telemetry\docker\Test-TelemetryStack.ps1
```

It starts the stack, checks the Grafana data sources and the dashboard, runs the server two times with one
`inventor_skill` call each, finds the calls in Prometheus and Tempo, and stops the stack (`-KeepRunning` leaves it
running). Each check writes `PASS` or `FAIL`, and the exit code is 0 only when all pass.

`.github/workflows/telemetry-stack.yml` runs the same script on a Linux runner, only for a change that can break the
stack. Do not make it a required check: a pull request that it skips never gets a result.

## Delete the data

Stop the stack, then delete the folders in the table of Step A. For Step B, run `docker compose down -v`.

## Read the dashboard

Grafana loads "TylerWarner Inventor MCP" from `Tools/Telemetry/grafana/dashboards/inventor-mcp.json`. The time range at the top
sets the range of each count.

The service name is `TylerWarner.InventorMcp.Server` from version 4.0.0. Data from an earlier version has the service
name `InventorMcp.Server`, and the dashboard does not show it.

| Row | Panel | How to read it |
| --- | --- | --- |
| 1 | Calls by tool | Calls each second. |
| 1 | Failed calls by tool | Calls with an outcome that is not `ok`. A `bridge-error` is often expected (ex. while Inventor starts). |
| 1 | Failures by outcome and error type | Which errors happen most. |
| 1 | Duration p50 and p95 by tool | Click a point with a marker to open the trace of that call. |
| 1 | Calls above 10 s by tool | Calls longer than the limit of the server instructions. A long snippet can stop Inventor. |
| 1 | Calls by version, client and release | Which clients use which release, and how two server versions compare. |
| 2 | main thread against the whole call | The gap between the lines is the wait: other servers, document opens, and the bridge. |
| 2 | Bridge queue wait | The wait behind an earlier call of the same server. |
| 3 | Skill reads | The reads of each skill, through `inventor_skill` and through Skills over MCP. |
| 3 | Skill reads and snippets, by session | Each `service.instance.id` is one session. An `inventor_skill` row with no skill name is a `list` call. |
| 4 | Connected servers by release | Against the dashed line at 16, the limit of the add-in. |
| 5 | Dialogs by type and action | `clicked`: the server answered it. `needs-person`: it stayed open for the user. |
| 5 | Slow snippets | Traces of `inventor_eval_csharp` longer than 5 s. |
| 6 | Sick features by status | Sick features that `inventor_health` reported. A call can be `ok` and leave a wrong model, ex. `DriverLost` after a hole that cut nothing. |

A count uses `increase(...[$__range] anchored)`, which gives whole numbers. A rate each second is an estimate.

## Check that a model lists the skills one time

The server instructions tell a model to call `inventor_skill` with `list` one time, before its first task. Check it in
real sessions:

1. Start the stack, and set `OTEL_EXPORTER_OTLP_ENDPOINT` for the server.
2. In each client, start a new session outside this repository. Give it 2 tasks, ex. "Read the parameters of the
	active part", then "Add a 10 mm hole through the center of the top face".
3. In "Skill reads and snippets, by session", find the session. It is correct when there is exactly one `list` row,
	before the first call on a document, and the skill reads fit the tasks (ex. `snippets` before the first
	`inventor_eval_csharp`).
4. Start one more session with a question that does not use Inventor (ex. "What is 2 + 2?"). It must have no
	`inventor_skill` call.

A client that restarts the server gets a new `service.instance.id`, and one more `list` there is correct.

## Other viewers

Any OTLP viewer, ex. the Aspire dashboard, can take the data for a live look. With no Collector, only the server's
guard applies. The repository supports only the stack above (`Docs/Research/OpenTelemetry-Findings.md`,
"Aspire was removed").

Claude Code can export its own traces, but as separate traces, because it sends no trace context to a stdio server.
Do not send them to this Collector. Their attributes can hold prompts and tool input, so send them only to a viewer
that keeps the data on this machine.
