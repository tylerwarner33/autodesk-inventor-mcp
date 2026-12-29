using System.Globalization;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Setup;
using TylerWarner.InventorMcp.Server.Telemetry;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Serilog;

// The installer registers the server in the Claude apps with these commands. They start no MCP server.
if (SetupCommand.Matches(args))
{
	Environment.ExitCode = SetupCommand.Run(args, Console.Out);

	return;
}

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// Stdio carries the MCP protocol on stdout.
// Any provider that writes there corrupts the stream, so logging goes to a file and nowhere else.
string logDirectory = DataFolder.FullPath;

_ = Directory.CreateDirectory(logDirectory);

TelemetrySettings telemetry = TelemetrySettings.Read(Environment.GetEnvironmentVariable);

// The default template of the file sink, and the same with the trace ID, which Serilog takes from Activity.Current.
const string DefaultLineTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}";
const string TracedLineTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj} {TraceId}{NewLine}{Exception}";

Log.Logger = new LoggerConfiguration()
	.MinimumLevel.Information()
	// Kept by age, not by count: each server process writes its own file, so with many clients a count limit deletes
	// the files of the same day.
	.WriteTo.File(
		Path.Combine(logDirectory, "server-.log"),
		// With telemetry on, each line inside a span ends with its trace ID, so a line leads to its trace.
		outputTemplate: telemetry.Enabled ? TracedLineTemplate : DefaultLineTemplate,
		formatProvider: CultureInfo.InvariantCulture,
		rollingInterval: RollingInterval.Day,
		retainedFileCountLimit: null,
		retainedFileTimeLimit: TimeSpan.FromDays(14))
	.CreateLogger();

builder.Logging.ClearProviders();
_ = builder.Logging.AddSerilog(Log.Logger, dispose: true);

if (telemetry.Enabled)
{
	builder.AddServerTelemetry();
	Log.Information("Telemetry on, endpoint {Endpoint}.", telemetry.Endpoint);
}
else
{
	Log.Information("Telemetry off.");
}

// Read one time, at start, so an edit of the user's file has no effect until a person restarts the server.
// See DialogSettings.Load.
DialogSettings dialogSettings = DialogSettings.Load();

Log.Information(
	"Dialog settings read. User file {UserFile} {UserFileState}.",
	DialogSettings.UserFilePath,
	File.Exists(DialogSettings.UserFilePath) ? "applied" : "not found");

foreach (string problem in dialogSettings.Problems)
	Log.Warning("Dialog settings: {Problem}", problem);

// One instance for both routes, inventor_skill and the Skills over MCP extension, so the files are read once.
SkillCatalog skillCatalog = new();
_ = builder.Services.AddInventorServices(skillCatalog, () => dialogSettings);

// Read one time, at start, so a model cannot change them. Only the "Always allow" list is read again, and a process
// trusts only the entries from start and from an answer of the user. See SafetySettings and AlwaysAllowList.
SafetySettings safety = SafetySettings.Load();
_ = builder.Services.AddSingleton(provider => new AlwaysAllowList(
	SafetySettings.LocalFilePath,
	safety,
	provider.GetRequiredService<PendingConfirmations>()));

Log.Information(
	"Tools {Tools}. Confirmation of write tools {Confirmation}. Always allow {AlwaysAllow}. User file {UserFile} {UserFileState}.",
	safety.ReadOnlyTools ? "read-only" : "all",
	safety.ConfirmWriteTools ? "on" : "off",
	safety.CanAlwaysAllow ? $"[{string.Join(", ", safety.AlwaysAllowTools)}]" : "off",
	SafetySettings.LocalFilePath,
	File.Exists(SafetySettings.LocalFilePath) ? "found" : "not found");

foreach (string problem in safety.Problems)
	Log.Warning("Safety settings: {Problem}", problem);

// The modeling rules go to every client in the initialize response, not only to agents that read .agents/rules.
_ = builder.Services
	.AddMcpServer(static options =>
	{
		options.ServerInfo = ServerIdentity.Create();
		options.ServerInstructions = ReadServerInstructions();
	})
	.WithStdioServerTransport()
	.WithHungCallWatch()
	.WithInventorTools(safety)
	.WithInventorPanels(safety)
	// inventor_skill serves the same skills, so the server starts without the extension when the SDK refuses them.
	.WithInventorSkills(
		skillCatalog,
		static exception => Log.Warning(exception, "The Skills over MCP extension is off. inventor_skill still serves the skills."))
	.WithInventorCallFilter(
		safety,
		static (tool, outcome, release, selection) => Log.Information(
			"Tool {Tool} finished. Result {Outcome}, release {Release}, selection {Selection}.",
			tool,
			outcome,
			release,
			selection));

IHost host = builder.Build();

InventorTool.ResultLogger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TylerWarner.InventorMcp.Server.ToolResults");

BridgeClient connection = host.Services.GetRequiredService<BridgeClient>();
ServerTelemetry.ConnectionState = () => (connection.IsConnected, connection.ReleaseYear);

// The viewer exports clean up at each server start, so they do not stay on disk when the user does not use the viewer.
TimeProvider time = host.Services.GetRequiredService<TimeProvider>();
_ = Task.Run(() =>
{
	try
	{
		ViewerExports.DeleteOld(time.GetUtcNow());
	}
	catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
	{
		Log.Warning(exception, "The server could not delete the old viewer exports. The next export deletes them.");
	}
});

await host.RunAsync();

static string ReadServerInstructions()
{
	using Stream stream = typeof(BridgeClient).Assembly.GetManifestResourceStream("TylerWarner.InventorMcp.Server.ServerInstructions.md")
		?? throw new InvalidOperationException("The embedded resource ServerInstructions.md is missing.");

	using StreamReader reader = new(stream);

	return reader.ReadToEnd();
}
