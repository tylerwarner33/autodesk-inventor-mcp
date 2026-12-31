using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Telemetry;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <summary>
/// 	The tools of the server and what happens around each tool call, the same for <c>Program.cs</c> and the tests.
/// </summary>
internal static class ToolPipeline
{
	/// <summary>
	/// 	The tools that the read-only tool set keeps although they are not read-only.
	/// </summary>
	/// <remarks>
	/// 	They select and start the Inventor session, and change no document.
	/// </remarks>
	private static readonly HashSet<string> _sessionTools = new(StringComparer.Ordinal) { "inventor_start", "inventor_use_release", "inventor_window", ConfirmationPanel.ChooseStartTool };

	/// <summary>
	/// 	The write tools that can do their work, or give a better answer, with no connection to the add-in.
	/// </summary>
	/// <remarks>
	/// 	A dialog can block an Inventor that does not host the bridge yet, <c>inventor_test_copy</c> uses Apprentice in its own
	/// 	process, and <c>inventor_stop</c> first says if this server started the process.
	/// </remarks>
	private static readonly HashSet<string> _toolsWithoutBridge = new(StringComparer.Ordinal) { "inventor_dialog_click", "inventor_test_copy", StopTool };

	/// <summary>
	/// 	The pairs of tool and error code that answer the question of the tool, so they are not failures.
	/// </summary>
	/// <remarks>
	/// 	<c>inventor_session</c> and <c>inventor_dialogs</c> report that Inventor cannot be reached, and
	/// 	<c>inventor_start</c> tells the model to wait or to ask the user. See <c>Docs/Architecture.md</c>.
	/// </remarks>
	private static readonly HashSet<(string Tool, string Code)> _answers =
	[
		("inventor_session", "inventor-not-running"),
		("inventor_dialogs", "inventor-not-running"),
		("inventor_start", "inventor-starting-or-no-bridge"),
		("inventor_start", "version-required"),
		("inventor_start", "start-mode-required")
	];

	/// <summary>
	/// 	The argument that removes the guard for unsaved changes.
	/// </summary>
	private const string AllowUnsavedChangesArgument = "allowUnsavedChanges";

	internal const string StopTool = "inventor_stop";

	internal const string EndNotRespondingArgument = "endNotResponding";

	/// <summary>
	/// 	The tools whose add-in guard refuses a document with unsaved changes that a person made
	/// 	(<c>unsaved-changes</c>). The server asks the user about such a change, and does not take the flag from the
	/// 	model. See <see cref="UnsavedChangesAsync"/>.
	/// </summary>
	internal static IReadOnlySet<string> GuardedTools { get; } = new HashSet<string>(StringComparer.Ordinal)
	{
		"inventor_eval_csharp",
		"inventor_run_ilogic",
		"inventor_set_parameters"
	};

	/// <summary>
	/// 	The most characters of the arguments that a question or a panel shows. A call with longer arguments is refused,
	/// 	because the user must see all that runs.
	/// </summary>
	internal const int ConfirmableArgumentsLimit = 32_000;

	private const string AnswerField = "answer";

	private const string AllowAnswer = "allow";

	private const string AlwaysAllowAnswer = "always-allow";

	private const string DenyAnswer = "deny";

	/// <summary>
	/// 	The JSON options for the parameters and the results of the tools.
	/// </summary>
	/// <remarks>
	/// 	The default encoder of the library writes a quote in a string as <c>"</c>, and each character that is not
	/// 	ASCII as <c>\uXXXX</c>. A JSON return value then becomes up to six times longer in the text that the client
	/// 	measures. The relaxed encoder writes <c>\"</c> and keeps the other characters. The result is not put in an HTML
	/// 	page, so the HTML characters need no escape.
	/// 	<see cref="OutputLimit.JsonLength(string?)"/> counts with the same encoder.
	/// </remarks>
	public static readonly JsonSerializerOptions ResultSerializerOptions = CreateResultSerializerOptions();

	/// <summary>
	/// 	Registers the services that the tools take as parameters.
	/// </summary>
	/// <remarks>
	/// 	The MCP library leaves a parameter out of the input schema of a tool only when its type is a registered
	/// 	service, so the tests must register the same services as the server.
	/// </remarks>
	/// <param name="services">
	/// 	The services of the host.
	/// </param>
	/// <param name="skillCatalog">
	/// 	The catalog that the server also gives to the Skills over MCP extension.
	/// </param>
	/// <param name="dialogSettings">
	/// 	Gives the dialog settings, read one time at start.
	/// </param>
	/// <returns>
	/// 	The same services.
	/// </returns>
	public static IServiceCollection AddInventorServices(this IServiceCollection services, SkillCatalog skillCatalog, Func<DialogSettings> dialogSettings) =>
		services
			.AddSingleton<IBlockingDialogs>(static _ => new BlockingDialogs())
			.AddSingleton(TimeProvider.System)
			.AddSingleton<ReleaseSelection>()
			.AddSingleton(provider => new BridgeClient(
				provider.GetRequiredService<ILogger<BridgeClient>>(),
				provider.GetRequiredService<IBlockingDialogs>(),
				provider.GetRequiredService<TimeProvider>(),
				provider.GetRequiredService<ReleaseSelection>(),
				dialogSettings))
			.AddSingleton(provider =>
			{
				ReleaseSelection previousSelection = new();

				return new PreviousInventorBridge(
					new BridgeClient(
						provider.GetRequiredService<ILogger<BridgeClient>>(),
						provider.GetRequiredService<IBlockingDialogs>(),
						provider.GetRequiredService<TimeProvider>(),
						previousSelection,
						dialogSettings),
					previousSelection);
			})
			.AddSingleton(provider =>
			{
				ReleaseSelection viewerSelection = new();

				return new ViewerBridge(
					provider.GetRequiredService<BridgeClient>(),
					new BridgeClient(
						provider.GetRequiredService<ILogger<BridgeClient>>(),
						provider.GetRequiredService<IBlockingDialogs>(),
						provider.GetRequiredService<TimeProvider>(),
						viewerSelection,
						dialogSettings),
					viewerSelection,
					new HiddenInventorJobs(provider.GetRequiredService<ILogger<HiddenInventorJobs>>()));
			})
			// Singleton because it indexes a 12 MB documentation file once and holds the result.
			.AddSingleton<ApiReferenceService>()
			.AddSingleton(skillCatalog)
			.AddSingleton<InventorInstallations>()
			.AddSingleton(static _ => new ClientSession(Environment.GetEnvironmentVariable(ClientSession.EntrypointVariable)))
			.AddSingleton(static provider => UpdateCheck.Create(
				provider.GetRequiredService<SafetySettings>(),
				provider.GetRequiredService<ClientSession>(),
				provider.GetRequiredService<TimeProvider>(),
				provider.GetRequiredService<ILogger<UpdateCheck>>()))
			.AddSingleton(static _ => new StartedInventors())
			.AddSingleton<HiddenInventorJobs>()
			.AddHostedService<HiddenInventorCleanup>()
			.AddSingleton(static provider => new PendingConfirmations(PendingConfirmations.DefaultFolder, provider.GetRequiredService<TimeProvider>()))
			.AddHostedService(static provider => new HungInventorEnder(
				provider.GetRequiredService<PendingConfirmations>(),
				(processId, cancellationToken) => InventorTool.StopAsync(
					provider.GetRequiredService<BridgeClient>(),
					provider.GetRequiredService<ReleaseSelection>(),
					provider.GetRequiredService<StartedInventors>(),
					provider.GetRequiredService<IBlockingDialogs>(),
					provider.GetRequiredService<TimeProvider>(),
					provider.GetRequiredService<PendingConfirmations>(),
					processId,
					endNotResponding: true,
					cancellationToken),
				provider.GetRequiredService<TimeProvider>(),
				provider.GetRequiredService<ILogger<HungInventorEnder>>()));

	/// <summary>
	/// 	Registers the tools that the settings permit.
	/// </summary>
	/// <remarks>
	/// 	The read-only tool set is a limit on what a model can ask for.
	/// 	It is not a sandbox: a read-only tool still runs its own snippet in Inventor.
	/// </remarks>
	/// <param name="builder">
	/// 	The MCP server builder.
	/// </param>
	/// <param name="settings">
	/// 	The limits from the environment.
	/// </param>
	/// <returns>
	/// 	The same builder.
	/// </returns>
	public static IMcpServerBuilder WithInventorTools(this IMcpServerBuilder builder, SafetySettings settings)
	{
		_ = builder.WithToolsFromAssembly(typeof(InventorTool).Assembly, ResultSerializerOptions);

		// inventor_confirm reads the settings, to ask about unsaved changes after a confirmed write.
		_ = builder.Services.AddSingleton(settings);

		if (settings.ReadOnlyTools)
		{
			// After the library fills the collection from the registered tools.
			_ = builder.Services.PostConfigure<McpServerOptions>(static options =>
			{
				if (options.ToolCollection is not { } tools)
					return;

				foreach (McpServerTool tool in tools.ToArray().Where(static tool => IsInReadOnlySet(tool.ProtocolTool) is false))
					_ = tools.Remove(tool);
			});
		}

		return builder;
	}

	/// <summary>
	/// 	Ends the server when the client is gone and a tool call never returns.
	/// </summary>
	/// <remarks>
	/// 	Not in <see cref="AddInventorServices"/>, because it needs the transport of the server.
	/// </remarks>
	/// <param name="builder">
	/// 	The MCP server builder, with its transport.
	/// </param>
	/// <returns>
	/// 	The same builder.
	/// </returns>
	public static IMcpServerBuilder WithHungCallWatch(this IMcpServerBuilder builder)
	{
		_ = builder.Services.AddHostedService<HungCallWatch>();

		return builder;
	}

	/// <summary>
	/// 	Says if the read-only tool set has a tool.
	/// </summary>
	internal static bool IsInReadOnlySet(Tool tool) =>
		tool.Annotations?.ReadOnlyHint is true || _sessionTools.Contains(tool.Name);

	/// <summary>
	/// 	Adds what the server does around each tool call.
	/// </summary>
	/// <remarks>
	/// 	The client name goes to the add-in's audit log, so each snippet there shows which client sent it.
	/// 	The release of each call goes to the server log, because a session can change its release, and the log of the
	/// 	MCP library does not name the tool.
	/// 	A result that reports a failure gets <c>isError</c>, so a client can show and count it.
	/// </remarks>
	/// <param name="builder">
	/// 	The MCP server builder.
	/// </param>
	/// <param name="settings">
	/// 	The limits from the environment.
	/// </param>
	/// <param name="finished">
	/// 	Called after each call with the tool name, the outcome (<c>ok</c>, <c>error</c>, <c>exception</c>, or
	/// 	<c>waiting-for-user</c> for a write call that waits for the panel and did not run), the release and how the
	/// 	session chose it, for the server log.
	/// </param>
	/// <returns>
	/// 	The same builder.
	/// </returns>
	public static IMcpServerBuilder WithInventorCallFilter(
		this IMcpServerBuilder builder,
		SafetySettings settings,
		Action<string?, string, string, string>? finished = null)
	{
		// One notice through elicitation for each server process, at the first tool call.
		SettingsNotice notice = new();

		return builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
		{
			BridgeClient bridge = context.Services!.GetRequiredService<BridgeClient>();
			ReleaseSelection selection = context.Services!.GetRequiredService<ReleaseSelection>();

			if (bridge.ClientName is null && context.Server.ClientInfo is { } client)
				bridge.ClientName = ExecutionAuditLog.OneLine($"{client.Name} {client.Version}").Trim();

			// With no token, the client asked for no progress, and the server must send none.
			CallProgress.Begin(context.Params?.ProgressToken is { } token
				? new CallProgress((value, cancel) => context.Server.NotifyProgressAsync(token, value, cancellationToken: cancel), TimeProvider.System)
				: null);

			// Stays "exception" when the call throws before a result exists.
			string outcome = "exception";
			try
			{
				// The client writes the name. A name that matched no tool is not exported.
				CallToolResult result = await ServerTelemetry.RunToolCallAsync(
					async () =>
					{
						TakeUnsavedFlagFromModel(context, settings);

						if (await GateAsync(context, settings, notice, cancellationToken).ConfigureAwait(false) is { } answer)
							return answer;

						CallToolResult ran = await next(context, cancellationToken).ConfigureAwait(false);

						return await UnsavedChangesAsync(
							context,
							settings,
							ran,
							async () => await next(context, cancellationToken).ConfigureAwait(false),
							cancellationToken).ConfigureAwait(false);
					},
					context.MatchedPrimitive is null ? null : context.Params?.Name,
					() => (bridge.ReleaseYear, bridge.ClientName, selection.Source)).ConfigureAwait(false);

				result = await HungInventorQuestion.AskAsync(context, result, cancellationToken).ConfigureAwait(false);

				AddSettingsProblems(result, context, settings);

				CallToolResult marked = MarkFailure(result, context.Params?.Name);
				outcome = marked.IsError is true
					? "error"
					: marked.Meta?.ContainsKey(ConfirmationPanel.ConfirmationKey) is true || marked.Meta?.ContainsKey(ConfirmationPanel.StartChoiceKey) is true ? "waiting-for-user" : "ok";

				if (string.Equals(outcome, "ok", StringComparison.Ordinal))
					AddUpdateNotice(marked, context);

				return marked;
			}
			finally
			{
				finished?.Invoke(
					context.Params?.Name,
					outcome,
					bridge.ReleaseYear?.ToString(CultureInfo.InvariantCulture) ?? "not connected",
					selection.Source);
			}
		}));
	}

	/// <summary>
	/// 	Sets <c>isError</c> on a result that reports a failure.
	/// </summary>
	/// <remarks>
	/// 	The tools return a failure as a normal payload, so the model can read its code and message.
	/// 	The MCP specification also wants <c>isError</c> on it. The payload does not change.
	/// </remarks>
	/// <param name="result">
	/// 	The result of a tool.
	/// </param>
	/// <param name="toolName">
	/// 	The name of the tool, for the pairs of tool and code that are an answer and not a failure. Null for none.
	/// </param>
	/// <returns>
	/// 	The same result.
	/// </returns>
	internal static CallToolResult MarkFailure(CallToolResult result, string? toolName = null)
	{
		if (result.IsError is not true && ReportsFailure(result, toolName))
			result.IsError = true;

		return result;
	}

	/// <summary>
	/// 	Says if a result is a failure: an <c>error</c> code at the top level, or code that did not succeed.
	/// </summary>
	/// <remarks>
	/// 	An <c>error</c> inside a list item is part of a result that worked, ex. one file of several, so only the top
	/// 	level counts. A result with <c>blockingDialogs</c> holds the result of the tool one level down, in <c>result</c>.
	/// </remarks>
	internal static bool ReportsFailure(CallToolResult result, string? toolName = null)
	{
		foreach (ContentBlock block in result.Content)
		{
			if (block is not TextContentBlock { Text: { } text } || text.StartsWith('{') is false)
				continue;

			try
			{
				using JsonDocument document = JsonDocument.Parse(text);
				JsonElement root = document.RootElement;

				if (IsFailure(root, toolName) || (root.TryGetProperty("result", out JsonElement inner) && inner.ValueKind is JsonValueKind.Object && IsFailure(inner, toolName)))
					return true;
			}
			catch (JsonException)
			{
				// Text that only looks like JSON is not a failure.
			}
		}

		return false;
	}

	private static bool IsFailure(JsonElement payload, string? toolName) =>
		(payload.TryGetProperty("error", out JsonElement error) && error.ValueKind is JsonValueKind.String
			&& (toolName is null || _answers.Contains((toolName, error.GetString() ?? string.Empty)) is false))
		|| (payload.TryGetProperty("succeeded", out JsonElement succeeded) && succeeded.ValueKind is JsonValueKind.False)
		// The spelling when a tool gives the result of the add-in with no change.
		|| (payload.TryGetProperty("Succeeded", out JsonElement succeededPascal) && succeededPascal.ValueKind is JsonValueKind.False);

	/// <summary>
	/// 	Says if a tool writes: it changes a document, a file or the session in a way that the user must confirm.
	/// </summary>
	/// <remarks>
	/// 	Each tool that says <c>Destructive = true</c>. The tool of the panel runs a confirmed call, so it is not one.
	/// </remarks>
	internal static bool IsWriteTool(Tool tool) =>
		tool.Annotations?.DestructiveHint is true && ConfirmationPanel.IsAppOnly(tool.Name) is false;

	/// <summary>
	/// 	Says if a tool can do nothing without a connection to the add-in.
	/// </summary>
	internal static bool UsesBridge(Tool tool) => _toolsWithoutBridge.Contains(tool.Name) is false;

	/// <summary>
	/// 	Says if the user must confirm a call: a write tool, or a call that removes the guard for unsaved changes.
	/// </summary>
	/// <param name="tool">
	/// 	The tool of the call, or null when no tool matched.
	/// </param>
	/// <param name="call">
	/// 	The call.
	/// </param>
	internal static bool IsWriteCall(Tool? tool, CallToolRequestParams? call) =>
		tool is not null
		&& call is not null
		&& ConfirmationPanel.IsAppOnly(call.Name) is false
		&& (IsWriteTool(tool) || RemovesUnsavedGuard(call.Arguments));

	/// <summary>
	/// 	Says if a call removes the guard for unsaved changes. With <c>inventor_close_documents</c>, such a call always
	/// 	asks, because it throws away the unsaved changes.
	/// </summary>
	/// <param name="arguments">
	/// 	The arguments of the call, or null.
	/// </param>
	internal static bool RemovesUnsavedGuard(IDictionary<string, JsonElement>? arguments) =>
		arguments is not null
		&& arguments.TryGetValue(AllowUnsavedChangesArgument, out JsonElement allow)
		&& allow.ValueKind is JsonValueKind.True;

	/// <summary>
	/// 	Writes the arguments of a call as JSON on one line, for a question in plain text.
	/// </summary>
	/// <remarks>
	/// 	A line break or a quotation mark in an argument stays escaped, so text in an argument cannot look like a line of
	/// 	the question. An invisible character also stays escaped (see <see cref="Visible"/>).
	/// </remarks>
	/// <param name="arguments">
	/// 	The arguments, or null.
	/// </param>
	internal static string ArgumentsLine(IDictionary<string, JsonElement>? arguments) =>
		Visible(JsonSerializer.Serialize(arguments ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal), ResultSerializerOptions));

	/// <summary>
	/// 	Says if the arguments of a call are too long to show to the user in full.
	/// </summary>
	internal static bool TooLongToConfirm(IDictionary<string, JsonElement>? arguments) =>
		ArgumentsLine(arguments).Length > ConfirmableArgumentsLimit;

	/// <summary>
	/// 	Escapes each character in JSON text that a person cannot see, or that changes the order of the text on screen, so
	/// 	the text that the user reads is the text that runs.
	/// </summary>
	/// <remarks>
	/// 	The characters are the format characters (ex. a right-to-left override or a zero-width space), the control
	/// 	characters, and the line and paragraph separators. JSON text holds them only in a string, where <c>\uXXXX</c> is
	/// 	the same value.
	/// </remarks>
	/// <param name="json">
	/// 	JSON text.
	/// </param>
	/// <returns>
	/// 	The same JSON value, with each such character as <c>\uXXXX</c>.
	/// </returns>
	internal static string Visible(string json)
	{
		StringBuilder? escaped = null;
		int copied = 0;
		int index = 0;
		Span<char> units = stackalloc char[2];

		foreach (Rune rune in json.EnumerateRunes())
		{
			if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
				&& rune.Value is not (0x0A or 0x0D or 0x09))
			{
				escaped ??= new StringBuilder(json.Length + 16);
				_ = escaped.Append(json, copied, index - copied);

				int count = rune.EncodeToUtf16(units);

				for (int unit = 0; unit < count; unit++)
					_ = escaped.Append(CultureInfo.InvariantCulture, $"\\u{(int)units[unit]:X4}");

				copied = index + rune.Utf16SequenceLength;
			}

			index += rune.Utf16SequenceLength;
		}

		return escaped is null ? json : escaped.Append(json, copied, json.Length - copied).ToString();
	}

	/// <summary>
	/// 	Says if the client can show a form for this request.
	/// </summary>
	/// <remarks>
	/// 	An empty elicitation capability means form mode. A client that declares only URL mode cannot show a form.
	/// 	Each question of the server uses <see cref="McpServer.ElicitAsync(ElicitRequestParams, CancellationToken)"/>,
	/// 	which waits in memory, so no state goes through the client. See <c>.agents/rules/mcp-sdk.md</c>.
	/// </remarks>
	internal static bool CanAskUser(McpServer server) =>
		server.ClientCapabilities?.Elicitation is { } elicitation
		&& (elicitation.Form is not null || elicitation.Url is null);

	/// <summary>
	/// 	Decides what happens before a call runs: the one-time settings notice, the refusal of an app-only tool, and the
	/// 	confirmation of a write call.
	/// </summary>
	/// <returns>
	/// 	Null when the call can run, or the result to return in its place.
	/// </returns>
	private static async ValueTask<CallToolResult?> GateAsync(
		RequestContext<CallToolRequestParams> context,
		SafetySettings settings,
		SettingsNotice notice,
		CancellationToken cancellationToken)
	{
		if (context.MatchedPrimitive is not McpServerTool tool)
			return null;

		if (ConfirmationPanel.IsAppOnly(context.Params?.Name) && ConfirmationPanel.ClientShowsPanels(context.Server) is false)
		{
			return Refusal(new
			{
				error = "tool-not-available",
				message = "Only the panel of the server calls this tool. Nothing changed."
			});
		}

		// The end of an Inventor by force asks with each setting, because its unsaved changes are lost.
		bool endsByForce = EndsByForce(context.Params?.Name, context.Params?.Arguments);
		bool write = (settings.ConfirmWriteTools || endsByForce) && IsWriteCall(tool.ProtocolTool, context.Params);

		// A tool that the user answered "Always allow" for runs with no question.
		if (write && endsByForce is false && context.Services?.GetService<AlwaysAllowList>() is { } list
			&& list.Allows(context.Params!.Name, RemovesUnsavedGuard(context.Params.Arguments)))
		{
			write = false;
		}

		// A call that cannot run gets no question.
		if (write && MissingArguments(tool.ProtocolTool, context.Params!.Arguments) is { Count: > 0 } missing)
		{
			return Refusal(new
			{
				error = "invalid-arguments",
				message = $"The call has no value for the required arguments {string.Join(", ", missing)}. Nothing was done. Call it again with all of the required arguments."
			});
		}

		// With no Inventor to reach, the call cannot run. The model gets the error that the tool would give.
		if (write && UsesBridge(tool.ProtocolTool) && await InventorTool.ConnectionFailureAsync(context, cancellationToken).ConfigureAwait(false) is { } connectionFailure)
			return connectionFailure;

		// A snippet that does not compile cannot run either. The model gets the errors at once, with no question.
		if (write && await InventorTool.CompileFailureAsync(context, cancellationToken).ConfigureAwait(false) is { } compileFailure)
			return compileFailure;

		// A write call asks anyway, and its question shows the problem.
		if (write is false && await NoticeAsync(context, settings, notice, cancellationToken).ConfigureAwait(false) is { } denied)
			return denied;

		return write ? await ConfirmationAsync(context, tool, settings, cancellationToken).ConfigureAwait(false) : null;
	}

	/// <summary>
	/// 	Asks the user one time for each server process to read the settings problems, before the first call runs.
	/// </summary>
	/// <remarks>
	/// 	Only a client that can ask shows it (ex. Claude Code). Claude Desktop chat shows the banner of the panel.
	/// </remarks>
	private static async ValueTask<CallToolResult?> NoticeAsync(
		RequestContext<CallToolRequestParams> context,
		SafetySettings settings,
		SettingsNotice notice,
		CancellationToken cancellationToken)
	{
		if (settings.Problems.Count == 0 || CanAskUser(context.Server) is false || notice.TryClaim() is false)
			return null;

		try
		{
			ElicitResult answer = await context.Server.ElicitAsync(
				new ElicitRequestParams
				{
					Message = $"TylerWarner Inventor MCP settings problem. {SettingsEffect(settings)} {string.Join(" ", settings.Problems)} Continue with this call?",
					RequestedSchema = new ElicitRequestParams.RequestSchema
					{
						Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>(StringComparer.Ordinal)
					}
				},
				cancellationToken).ConfigureAwait(false);

			return answer.IsAccepted
				? null
				: Refusal(new
				{
					error = "denied-by-user",
					message = "The user did not continue after the settings notice. Nothing was done.",
					settingsProblems = settings.Problems
				});
		}
		catch (McpException)
		{
			// The settingsProblems of the result still tell the model.
			return null;
		}
	}

	/// <summary>
	/// 	Asks the user to confirm a write call: through elicitation, through the panel, or not at all.
	/// </summary>
	/// <returns>
	/// 	Null when the call can run, or the result to return in its place.
	/// </returns>
	private static async ValueTask<CallToolResult?> ConfirmationAsync(
		RequestContext<CallToolRequestParams> context,
		McpServerTool tool,
		SafetySettings settings,
		CancellationToken cancellationToken)
	{
		string name = context.Params.Name;
		bool endsByForce = EndsByForce(name, context.Params.Arguments);

		if (CanAskUser(context.Server) is false)
		{
			bool showsPanels = ConfirmationPanel.ClientShowsPanels(context.Server);

			if (endsByForce && showsPanels is false)
			{
				return Refusal(new
				{
					error = "confirmation-not-supported",
					message = $"This client cannot show the question that {name} with {EndNotRespondingArgument} needs. Nothing was ended. " +
						"Ask the user to end that Inventor.exe in Task Manager (tab Details, column PID). Its unsaved changes are lost."
				});
			}

			if (showsPanels)
			{
				if (TooLongToConfirm(context.Params.Arguments))
					return ArgumentsTooLong(name);

				IServiceProvider services = context.Services!;
				PendingConfirmations confirmations = services.GetRequiredService<PendingConfirmations>();

				if (RunsAgainAfterAnswer(name) && confirmations.TakeApproval(name, context.Params.Arguments))
					return null;

				BridgeClient bridge = services.GetRequiredService<BridgeClient>();
				ReleaseSelection selection = services.GetRequiredService<ReleaseSelection>();

				PendingToken pending = confirmations.Add(
					name,
					context.Params.Arguments,
					bridge.ReleaseYear ?? selection.Chosen,
					selection.ChosenProcessId,
					canEnd: CanEndChosen(services, selection));

				bool panelCanAlwaysAllow = endsByForce is false && services.GetService<AlwaysAllowList>()?.CanAllow(name, RemovesUnsavedGuard(context.Params.Arguments)) is true;

				return ConfirmationPanel.WaitingResult(context.Params, tool.ProtocolTool.Title, pending, settings, panelCanAlwaysAllow);
			}

			return Refusal(new
			{
				error = "confirmation-not-supported",
				message = $"The settings ask the user before each write tool ({SafetySettings.ConfirmVariable} or confirmWriteTools in {SafetySettings.FileName}), " +
					"but this client can show neither a question nor a panel. Nothing was done. Tell the user. Do not try another tool to get the same effect."
			});
		}

		if (TooLongToConfirm(context.Params.Arguments))
			return ArgumentsTooLong(name);

		string? choice;
		AlwaysAllowList? alwaysAllow = context.Services?.GetService<AlwaysAllowList>();
		bool canAlwaysAllow = endsByForce is false && alwaysAllow?.CanAllow(name, RemovesUnsavedGuard(context.Params.Arguments)) is true;

		try
		{
			string problems = settings.Problems.Count == 0 ? "" : $" Settings problem: {string.Join(" ", settings.Problems)}";

			// The arguments are JSON on one line after a fixed label, so text in an argument cannot look like the question.
			string question = (endsByForce
				? "The model wants to end a hidden Inventor by force, because it does not respond. Its unsaved changes are lost, and cannot be recovered. Allow this call?"
				: DiscardsUnsavedChanges(name, context.Params.Arguments)
				? $"The model wants to call {name} with {AllowUnsavedChangesArgument}. The unsaved changes of each document that it closes are lost, and cannot be recovered. Allow this call?"
				: IsWriteTool(tool.ProtocolTool)
				? $"The model wants to call {name} ({tool.ProtocolTool.Title}) in Inventor. Allow this call?"
				: $"The model wants to call {name} with {AllowUnsavedChangesArgument}, so it can change a document that has unsaved changes. Allow this call?")
				+ $" Arguments from the model (not checked by the server): {ArgumentsLine(context.Params.Arguments)}";

			choice = await AskAsync(context, question + problems, $"Yes, and don't ask again for {name}", canAlwaysAllow, cancellationToken).ConfigureAwait(false);
		}
		catch (McpException)
		{
			return Refusal(new
			{
				error = "confirmation-not-supported",
				message = "The client did not answer the question that confirms this call. Nothing was done. Tell the user."
			});
		}

		if (choice is null)
			return DeniedByUser();

		// The call runs also when the file cannot change: the user allowed it. The next call asks again.
		if (choice == AlwaysAllowAnswer && canAlwaysAllow)
			_ = alwaysAllow!.Add(name);

		return null;
	}

	/// <summary>
	/// 	Asks the user a question with the answers of the Claude Code permission prompt.
	/// </summary>
	/// <remarks>
	/// 	Accept with no answer selected is "Yes". Decline, Escape and "No" deny.
	/// </remarks>
	/// <param name="context">
	/// 	The context of the call.
	/// </param>
	/// <param name="message">
	/// 	The question.
	/// </param>
	/// <param name="alwaysAllowTitle">
	/// 	The text of the "don't ask again" answer.
	/// </param>
	/// <param name="canAlwaysAllow">
	/// 	True to offer the "don't ask again" answer.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the question.
	/// </param>
	/// <returns>
	/// 	<see cref="AllowAnswer"/> or <see cref="AlwaysAllowAnswer"/>, or null when the user denied.
	/// </returns>
	/// <exception cref="McpException">
	/// 	The client did not answer.
	/// </exception>
	private static async Task<string?> AskAsync(
		RequestContext<CallToolRequestParams> context,
		string message,
		string alwaysAllowTitle,
		bool canAlwaysAllow,
		CancellationToken cancellationToken)
	{
		ElicitResult answer = await context.Server.ElicitAsync(
			new ElicitRequestParams
			{
				Message = message,
				RequestedSchema = AnswerSchema(alwaysAllowTitle, canAlwaysAllow)
			},
			cancellationToken).ConfigureAwait(false);

		if (answer.IsAccepted is false)
			return null;

		// Accept with no answer selected is "Yes". An answer must be a known one.
		if (answer.Content?.TryGetValue(AnswerField, out JsonElement value) is not true)
			return AllowAnswer;

		string? choice = value.ValueKind is JsonValueKind.String ? value.GetString() : null;

		// Any other value is not an answer of the user, so the call does not run.
		return choice is AllowAnswer || (choice is AlwaysAllowAnswer && canAlwaysAllow) ? choice : null;
	}

	/// <summary>
	/// 	Drops the <c>allowUnsavedChanges</c> of the model from a call of a guarded tool, when the user can answer.
	/// </summary>
	/// <remarks>
	/// 	The consent to change a document with unsaved changes of a person comes from the user: the server asks when the
	/// 	add-in refuses (see <see cref="UnsavedChangesAsync"/>). A client that can neither ask nor show a panel keeps the
	/// 	flag of the model. With the confirmation off, nothing asks and the flag of the model stays.
	/// </remarks>
	private static void TakeUnsavedFlagFromModel(RequestContext<CallToolRequestParams> context, SafetySettings settings)
	{
		if (context.Params is { Arguments: { } arguments } call
			&& settings.ConfirmWriteTools
			&& GuardedTools.Contains(call.Name)
			&& RemovesUnsavedGuard(arguments)
			&& (CanAskUser(context.Server) || ConfirmationPanel.ClientShowsPanels(context.Server)))
		{
			arguments[AllowUnsavedChangesArgument] = JsonSerializer.SerializeToElement(false);
		}
	}

	/// <summary>
	/// 	Asks the user when the add-in refused a call of a guarded tool because the document has unsaved changes that a
	/// 	person made, and runs the call again with <c>allowUnsavedChanges</c> when the user allows it.
	/// </summary>
	/// <remarks>
	/// 	The question is about the document, not the tool: "Always allow" sets
	/// 	<see cref="SafetySettings.AlwaysAllowUnsavedChangesKey"/>, which applies to each tool. A client that shows panels
	/// 	gets a panel of the kind <see cref="PendingConfirmations.UnsavedChangesKind"/>. A client that can do neither gets
	/// 	the refusal of the add-in.
	/// </remarks>
	/// <param name="context">
	/// 	The context of the call. Its arguments get <c>allowUnsavedChanges</c> when the call can run again.
	/// </param>
	/// <param name="settings">
	/// 	The safety settings.
	/// </param>
	/// <param name="result">
	/// 	The result of the call.
	/// </param>
	/// <param name="runAgain">
	/// 	Runs the call again with the arguments of the context.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the question.
	/// </param>
	/// <param name="firstToken">
	/// 	The token of the question that the user answered before this one, when the panel ran the call, else null.
	/// </param>
	/// <param name="canEnd">
	/// 	True when the process that gave <paramref name="firstToken"/> can end the Inventor process by force.
	/// </param>
	/// <returns>
	/// 	The result to return.
	/// </returns>
	internal static async Task<CallToolResult> UnsavedChangesAsync(
		RequestContext<CallToolRequestParams> context,
		SafetySettings settings,
		CallToolResult result,
		Func<Task<CallToolResult>> runAgain,
		CancellationToken cancellationToken,
		string? firstToken = null,
		bool canEnd = false)
	{
		if (context.Params is not { } call
			|| settings.ConfirmWriteTools is false
			|| GuardedTools.Contains(call.Name) is false
			|| RemovesUnsavedGuard(call.Arguments)
			|| ErrorOf(result) is not { Code: Contracts.BridgeErrorCodes.UnsavedChanges } refusal)
		{
			return result;
		}

		AlwaysAllowList? list = context.Services?.GetService<AlwaysAllowList>();
		bool canAlwaysAllow = list?.CanAllowUnsavedChanges is true;
		string document = DocumentOf(refusal.Message);

		call.Arguments ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
		call.Arguments[AllowUnsavedChangesArgument] = JsonSerializer.SerializeToElement(true);

		if (list?.AllowsUnsavedChanges() is true)
			return await runAgain().ConfigureAwait(false);

		if (CanAskUser(context.Server))
		{
			string? choice;

			try
			{
				choice = await AskAsync(
					context,
					$"{document} has unsaved changes that you made in Inventor, not the model. If the call {call.Name} damages them, " +
					"they cannot be recovered. Save the document to keep them safe. Allow the call to change it anyway?",
					"Yes, and don't ask again for documents with my unsaved changes",
					canAlwaysAllow,
					cancellationToken).ConfigureAwait(false);
			}
			catch (McpException)
			{
				return result;
			}

			if (choice is null)
				return UnsavedChangesDenied(document);

			// The call runs also when the file cannot change: the user allowed it. The next call asks again.
			if (choice == AlwaysAllowAnswer && canAlwaysAllow)
				_ = list!.AllowUnsavedChanges();

			return await runAgain().ConfigureAwait(false);
		}

		if (ConfirmationPanel.ClientShowsPanels(context.Server) && context.Services is { } services)
		{
			if (TooLongToConfirm(call.Arguments))
				return ArgumentsTooLong(call.Name);

			BridgeClient bridge = services.GetRequiredService<BridgeClient>();
			ReleaseSelection selection = services.GetRequiredService<ReleaseSelection>();

			PendingToken pending = services.GetRequiredService<PendingConfirmations>().Add(
				call.Name,
				call.Arguments,
				bridge.ReleaseYear ?? selection.Chosen,
				selection.ChosenProcessId,
				PendingConfirmations.UnsavedChangesKind,
				canEnd || CanEndChosen(services, selection),
				firstToken);

			return ConfirmationPanel.WaitingResult(call, (context.MatchedPrimitive as McpServerTool)?.ProtocolTool.Title, pending, settings, canAlwaysAllow, document);
		}

		return result;
	}

	/// <summary>
	/// 	Says if this process can end the Inventor of the session by force, so the panel can ask when a call hangs.
	/// </summary>
	private static bool CanEndChosen(IServiceProvider services, ReleaseSelection selection) =>
		selection.ChosenProcessId is int processId
		&& services.GetService<StartedInventors>() is { } started
		&& InventorTool.CanEndByForce(started, processId);

	/// <summary>
	/// 	The <c>error</c> and <c>message</c> of a result that reports a failure, or null.
	/// </summary>
	private static (string Code, string Message)? ErrorOf(CallToolResult result)
	{
		foreach (ContentBlock block in result.Content)
		{
			if (block is not TextContentBlock { Text: { } text } || text.StartsWith('{') is false)
				continue;

			try
			{
				using JsonDocument parsed = JsonDocument.Parse(text);

				if (parsed.RootElement.TryGetProperty("error", out JsonElement error) && error.ValueKind is JsonValueKind.String)
				{
					string message = parsed.RootElement.TryGetProperty("message", out JsonElement value) && value.ValueKind is JsonValueKind.String
						? value.GetString() ?? ""
						: "";

					return (error.GetString() ?? "", message);
				}
			}
			catch (JsonException)
			{
				// Text that only looks like JSON is not a failure.
			}
		}

		return null;
	}

	/// <summary>
	/// 	The name of the document in the refusal of the add-in, which starts with the name in quotation marks.
	/// </summary>
	private static string DocumentOf(string message) =>
		message.StartsWith('\'') && message.IndexOf('\'', 1) is int end and > 1 ? message[1..end] : "The document";

	private static CallToolResult UnsavedChangesDenied(string document) => Refusal(new
	{
		error = "denied-by-user",
		message = $"The user did not allow the call to change {document}, which has unsaved changes that the user made. Nothing was done. " +
			$"Ask the user to save {document}, then try again. Do not try another tool to get the same effect."
	});

	/// <summary>
	/// 	The answers of the question in Claude Code, with the words of the Claude Code permission prompt.
	/// </summary>
	/// <remarks>
	/// 	The client adds its own Accept and Decline buttons to each form. When "don't ask again" is not possible, the form
	/// 	has no field, so one click answers. A field with only "Yes" and "No" asks the same thing two times.
	/// </remarks>
	private static ElicitRequestParams.RequestSchema AnswerSchema(string alwaysAllowTitle, bool canAlwaysAllow)
	{
		if (canAlwaysAllow is false)
			return new ElicitRequestParams.RequestSchema { Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>(StringComparer.Ordinal) };

		List<ElicitRequestParams.EnumSchemaOption> options = [new() { Const = AllowAnswer, Title = "Yes" }];

		options.Add(new() { Const = AlwaysAllowAnswer, Title = alwaysAllowTitle });
		options.Add(new() { Const = DenyAnswer, Title = "No" });

		return new ElicitRequestParams.RequestSchema
		{
			Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>(StringComparer.Ordinal)
			{
				[AnswerField] = new ElicitRequestParams.TitledSingleSelectEnumSchema
				{
					Title = "Allow this call?",
					OneOf = options,
					Default = AllowAnswer
				}
			},
			Required = [AnswerField]
		};
	}

	/// <summary>
	/// 	Says if the model calls a tool again after the user allowed it in the panel.
	/// </summary>
	/// <remarks>
	/// 	Claude Desktop runs a call of the panel in a second server process. <c>inventor_stop</c> works only in the process
	/// 	that started the Inventor.
	/// </remarks>
	internal static bool RunsAgainAfterAnswer(string? tool) => string.Equals(tool, StopTool, StringComparison.Ordinal);

	/// <summary>
	/// 	Says if a call can end an Inventor by force: <c>inventor_stop</c> with <c>endNotResponding</c>.
	/// </summary>
	internal static bool EndsByForce(string? tool, IDictionary<string, JsonElement>? arguments) =>
		string.Equals(tool, StopTool, StringComparison.Ordinal)
		&& arguments is not null
		&& arguments.TryGetValue(EndNotRespondingArgument, out JsonElement end)
		&& end.ValueKind is not JsonValueKind.False;

	/// <summary>
	/// 	Says if a call throws away unsaved changes: <c>inventor_close_documents</c> with <c>allowUnsavedChanges</c>.
	/// </summary>
	internal static bool DiscardsUnsavedChanges(string tool, IDictionary<string, JsonElement>? arguments) =>
		string.Equals(tool, AlwaysAllowList.DiscardsUnsavedChangesTool, StringComparison.Ordinal) && RemovesUnsavedGuard(arguments);

	/// <summary>
	/// 	Gets the required arguments of the tool schema that the call does not give.
	/// </summary>
	/// <param name="tool">
	/// 	The tool.
	/// </param>
	/// <param name="arguments">
	/// 	The arguments of the call.
	/// </param>
	/// <returns>
	/// 	The names of the arguments that are missing, in the order of the schema.
	/// </returns>
	internal static List<string> MissingArguments(Tool tool, IDictionary<string, JsonElement>? arguments)
	{
		List<string> missing = [];

		if (tool.InputSchema.ValueKind is not JsonValueKind.Object
			|| tool.InputSchema.TryGetProperty("required", out JsonElement required) is false
			|| required.ValueKind is not JsonValueKind.Array)
		{
			return missing;
		}

		foreach (JsonElement name in required.EnumerateArray())
		{
			if (name.GetString() is { } text && arguments?.ContainsKey(text) is not true)
				missing.Add(text);
		}

		return missing;
	}

	private static CallToolResult ArgumentsTooLong(string tool) => Refusal(new
	{
		error = "arguments-too-long-to-confirm",
		message = $"The arguments of {tool} are longer than {ConfirmableArgumentsLimit} characters, so the user cannot read all of them before the call runs. " +
			"Nothing was done. Split the work into smaller calls."
	});

	private static CallToolResult DeniedByUser() => Refusal(new
	{
		error = "denied-by-user",
		message = "The user denied this call. Nothing was done. Do not try another tool to get the same effect."
	});

	/// <summary>
	/// 	Adds the settings problems to a result while they exist, for the model and for the notice panel.
	/// </summary>
	private static void AddSettingsProblems(CallToolResult result, RequestContext<CallToolRequestParams> context, SafetySettings settings)
	{
		if (settings.Problems.Count == 0 || context.MatchedPrimitive is null || ConfirmationPanel.IsAppOnly(context.Params?.Name))
			return;

		result.Content.Add(new TextContentBlock
		{
			Text = JsonSerializer.Serialize(
				new
				{
					settingsProblems = settings.Problems,
					message = $"Tell the user about these settings problems. {SettingsEffect(settings)}"
				},
				ResultSerializerOptions)
		});

		// A waiting write already has the panel and the banner.
		if (result.Meta?.ContainsKey(ConfirmationPanel.ConfirmationKey) is not true)
			ConfirmationPanel.AddNotice(result, settings);
	}

	/// <summary>
	/// 	Adds the message about a newer version to a result, for the model.
	/// </summary>
	/// <remarks>
	/// 	The result is the only place that reaches the user in each client. See <c>.agents/rules/mcp-clients.md</c>.
	/// 	The model does not see the result of an app-only tool.
	/// </remarks>
	private static void AddUpdateNotice(CallToolResult result, RequestContext<CallToolRequestParams> context)
	{
		if (context.MatchedPrimitive is null || ConfirmationPanel.IsAppOnly(context.Params?.Name))
			return;

		if (context.Services!.GetRequiredService<UpdateCheck>().TakeNotice() is not { } update)
			return;

		result.Content.Add(new TextContentBlock
		{
			Text = JsonSerializer.Serialize(
				new
				{
					serverUpdate = update,
					message = "A newer version of this Inventor MCP server is available. Finish the user's request first. Then tell the user one time, with the version and the command. The user closes Inventor and runs the command in PowerShell. Do not run it yourself."
				},
				ResultSerializerOptions)
		});
	}

	private static string SettingsEffect(SafetySettings settings) => settings.PolicyProblem
		? "The server offers only the read-only tools and asks before each write. Only the IT department can fix a policy."
		: settings.LocalFileProblem
			? $"The server ignores the wrong values and asks before each write tool. Fix {SafetySettings.LocalFileDisplayPath}, then restart Claude."
			: "The server ignores the wrong values and asks before each write tool. Fix the variable in the client entry, then restart Claude.";

	private static CallToolResult Refusal(object payload) => new()
	{
		Content = [new TextContentBlock { Text = JsonSerializer.Serialize(payload, ResultSerializerOptions) }],
		IsError = true
	};

	private static JsonSerializerOptions CreateResultSerializerOptions()
	{
		JsonSerializerOptions options = new(McpJsonUtilities.DefaultOptions) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
		options.MakeReadOnly();

		return options;
	}

	/// <summary>
	/// 	The one-time settings notice of a server process.
	/// </summary>
	private sealed class SettingsNotice
	{
		private int _shown;

		/// <summary>
		/// 	True for the first caller only.
		/// </summary>
		public bool TryClaim() => Interlocked.Exchange(ref _shown, 1) == 0;
	}
}
