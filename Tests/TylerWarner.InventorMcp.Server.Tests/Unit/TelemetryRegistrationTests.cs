using TylerWarner.InventorMcp.Server.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The registration of the SDK: no log leaves the process, and the variables of the user reach the exporter.
/// </summary>
/// <remarks>
/// 	No test starts the host. The SDK would then listen to the static sources, and <see cref="AllowlistProcessor"/>
/// 	would change the spans of the tests that run at the same time.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class TelemetryRegistrationTests
{
	private const string ProtocolVariable = "OTEL_EXPORTER_OTLP_PROTOCOL";

	[Fact]
	public void NoLoggerProviderIsRegistered()
	{
		using IHost host = Build();

		// The builder is empty, so each provider here comes from the telemetry, and would export the log lines.
		Assert.Empty(host.Services.GetServices<ILoggerProvider>());
	}

	[Fact]
	public void TheServerSetsItsOwnDefaults()
	{
		using IHost host = Build();

		Assert.Equal(500, Exporter(host).TimeoutMilliseconds);
		Assert.Equal(10_000, MetricInterval(host));
	}

	[Fact]
	public void TheVariablesOfTheUserReachTheExporter()
	{
		using IHost host = Build(
			(ProtocolVariable, "http/protobuf"),
			(TelemetrySettings.ExportTimeoutVariable, "2000"),
			(TelemetrySettings.MetricExportIntervalVariable, "3000"));

		OtlpExporterOptions exporter = Exporter(host);

		Assert.Equal(new Uri("http://127.0.0.1:4999"), exporter.Endpoint);
		Assert.Equal(OtlpExportProtocol.HttpProtobuf, exporter.Protocol);
		Assert.Equal(2000, exporter.TimeoutMilliseconds);
		Assert.Equal(3000, MetricInterval(host));
	}

	private static OtlpExporterOptions Exporter(IHost host) =>
		host.Services.GetRequiredService<IOptionsMonitor<OtlpExporterOptions>>().CurrentValue;

	private static int? MetricInterval(IHost host) =>
		host.Services.GetRequiredService<IOptionsMonitor<MetricReaderOptions>>().CurrentValue
			.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds;

	/// <summary>
	/// 	Builds a host with the telemetry only. It reads the given variables, and not those of the process.
	/// </summary>
	private static IHost Build(params (string Name, string Value)[] variables)
	{
		HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(settings: null);

		_ = builder.Configuration.AddInMemoryCollection(
		[
			new(TelemetrySettings.EndpointVariable, "http://127.0.0.1:4999"),
			.. variables.Select(static variable => new KeyValuePair<string, string?>(variable.Name, variable.Value))
		]);

		builder.AddServerTelemetry();

		return builder.Build();
	}
}
