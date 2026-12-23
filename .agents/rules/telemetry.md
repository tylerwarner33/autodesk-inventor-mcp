---
name: Telemetry
description: How to add a span tag, a metric tag or an instrument to the server's OpenTelemetry, and keep the two allowlists the same
triggers:
  - Editing a file in Source/TylerWarner.InventorMcp.Server/Telemetry/
  - Adding a SetTag, a TagList, a span or an instrument anywhere in the server
  - Editing a config in Tools/Telemetry/, or the Grafana dashboard
  - Updating the ModelContextProtocol or OpenTelemetry packages
globs:
  - "Source/TylerWarner.InventorMcp.Server/Telemetry/**"
  - "Tools/Telemetry/**"
---

## The rule

Every exported value is planned. Two guards remove the rest: the server (`AllowlistProcessor` and the metric view in
`TelemetryRegistration`) and the Collector (`transform/allowlist` in both `Tools/Telemetry/**/otel-collector.yaml`).
See `Docs/Telemetry.md`, "What is sent".

## Add a tag

1. Add the name as a constant in `TelemetryTags`, and add it to `Allowed`. `AllowedOnMetrics` follows, without the IDs
	of one session or one request.
2. Set it through the constant, never a string literal. `TelemetryTagsTests.ServerSetsNoTagWithALiteralName` fails on
	a literal.
3. Add it to the `keep_keys` lists of both Collector configs. `TelemetryTagsTests.CollectorKeepsTheSameTagsAsTheServer`
	fails when they differ.
4. Send only a fixed kind of value. A value from outside the server goes through a `TelemetryTags.*Value` method that
	sends `other` for an unknown value (ex. `ExceptionTypeValue`, `BridgeErrorValue`). Never a path, a document name,
	snippet text, a dialog text or an exception message. See `AGENTS.md`, "No Private Data in the Repository": the same
	data must not leave the machine either.
5. Add the tag to the tables in `Docs/Telemetry.md`, "What is sent".

## Add an instrument

1. Create it in `ServerTelemetry`, with a name that starts with `inventor.`, a unit (`s` for a duration, `{call}` for
	a count), and a record method. A duration histogram in `s` gets the buckets of the MCP conventions from the view.
2. Test it with `TelemetryCapture` in a unit test. The meters are static and the tests run in parallel, so find the
	measurements of a test by a value that only it uses.
3. Check the Prometheus name (a unit suffix and `_total`) in the Prometheus UI, then add a panel to
	`Tools/Telemetry/grafana/dashboards/inventor-mcp.json` and a line to `Docs/Telemetry.md`, "Read the dashboard".

## A library update

`LibraryTelemetryTests` checks the span name, the source name and the tags of the MCP library. When it fails after an
update of `ModelContextProtocol`, change `ServerTelemetry.LibrarySourceName` or the allowlist, and correct the facts
below.

What the library does (2.3.0):

- The source and the meter are `Experimental.ModelContextProtocol`. It makes one span for each request, and only when the
	source has a listener. In the call tool filter, `Activity.Current` is that span, so never start a second one.
- **The status text of a failed span is the text of the `isError` result.** So the allowlist processor clears it.
- It adds its own `error.type` after the server set one, so a span can have two tags with one key. `SetTag(key, null)`
	removes one.
- The name of an unknown tool, prompt or method, which the client writes, goes into the span name and the tags. So the
	server makes the span name again from known names, and does not export the library's meter.

## Facts that the setup depends on

- **Counts of short processes.** Each server process is its own series and lives for one session. A scrape has no start
	time, so the first sample of a counter is already 1, and `increase()` did not count the first calls. So the Collector
	pushes OTLP to Prometheus, which writes a 0 at the start time (`created-timestamp-zero-ingestion`). Each count in the
	dashboard uses `[$__range] anchored`, because the plain `increase` extrapolates.
- **Use `127.0.0.1` in the endpoint.** `http://localhost:4317` sent nothing, with the Collector on `127.0.0.1` only.
- **The end of the server waits for the last export.** With the default timeout of the SDK (10 s) and no Collector, it
	took 6 to 15 s. With 500 ms, it took less than 2 s.
- **`UseOtlpExporter()` turns on the logs too**, and a log can name a client file. `AddOtlpExporter()` on the traces and on
	the metrics does not, but it does not read the variables for one signal (ex. `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT`).
- **Claude Code** passes an `OTEL_*` variable only from the `env` of the MCP entry, not from its own environment. It sends
	no `traceparent` to a stdio server.
- **"Root span not yet received" in Tempo** is the `subscriptions/listen` request, which stays open for the session.
- The outcome measures the API call, not the model: a feature that cut nothing was `ok`. `inventor.health.sick_features`
	covers a part of that.
- Grafana errors about missing `plugins` and `alerting` folders, and `no jobs found` from Tempo, are harmless.
- In Windows PowerShell 5.1, `ProcessStartInfo.UseShellExecute` is true by default. A script must set it to false.
- The Aspire dashboard is not in the stack: it keeps data in memory only, and it ran with no access control.

## Check by hand

Start the stack (`Tools/Telemetry/powershell/Start-TelemetryStack.ps1`), point a server at `http://127.0.0.1:4317`, and read the
trace in Tempo. Stdout must hold only JSON-RPC lines.
