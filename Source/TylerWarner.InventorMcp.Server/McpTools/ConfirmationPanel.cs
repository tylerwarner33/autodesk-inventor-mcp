using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <summary>
/// 	The MCP App panel: the confirmation of a write tool, and the notice of a settings problem.
/// </summary>
/// <remarks>
/// 	Claude Desktop chat cannot ask through elicitation for a local server, but it shows an MCP App under a tool call.
/// 	A tool has a panel only when its entry in <c>tools/list</c> names the resource. A result alone shows no panel.
/// 	Only this file and <see cref="ModelViewer"/> use the MCP Apps extension, which is experimental in the C# SDK, so a
/// 	change of the API changes two files. See <c>Docs/Tool-Settings.md</c>, "How the client asks you", and <c>.agents/rules/mcp-clients.md</c>.
/// </remarks>
[McpServerResourceType]
internal static class ConfirmationPanel
{
	/// <summary>
	/// 	The URI of the panel.
	/// </summary>
	// The ui:// URI names the resource for the host. It is not a location on a computer or on the internet.
#pragma warning disable S1075
	public const string ResourceUri = "ui://inventor-mcp/panel.html";
#pragma warning restore S1075

	/// <summary>
	/// 	The tool that the panel calls with the user's answer.
	/// </summary>
	public const string ConfirmTool = "inventor_confirm";

	/// <summary>
	/// 	The tool that the panel calls to open the user's settings file.
	/// </summary>
	public const string OpenSettingsTool = "inventor_open_settings";

	/// <summary>
	/// 	The tool that the panel calls with the user's answer to the start question.
	/// </summary>
	public const string ChooseStartTool = "inventor_choose_start";

	/// <summary>
	/// 	The tool that a panel calls when it shows a question, to learn if the user answered it before.
	/// </summary>
	public const string QuestionStateTool = "inventor_question_state";

	/// <summary>
	/// 	The tool that shows the start question in the panel.
	/// </summary>
	public const string StartTool = "inventor_start";

	/// <summary>
	/// 	The key of the result <c>_meta</c> that holds the call to confirm.
	/// </summary>
	public const string ConfirmationKey = "inventormcp/confirmation";

	/// <summary>
	/// 	The key of the result <c>_meta</c> that holds the settings problems.
	/// </summary>
	public const string SettingsKey = "inventormcp/settings";

	/// <summary>
	/// 	The key of the result <c>_meta</c> of <c>inventor_confirm</c> that tells if "Always allow" was saved.
	/// </summary>
	public const string AlwaysAllowKey = "inventormcp/always-allow";

	/// <summary>
	/// 	The key of the result <c>_meta</c> of <c>inventor_start</c> that holds the start question.
	/// </summary>
	public const string StartChoiceKey = "inventormcp/start-choice";

	/// <summary>
	/// 	The key of the result <c>_meta</c> of <c>inventor_choose_start</c> that tells if the choice was saved.
	/// </summary>
	public const string StartSavedKey = "inventormcp/start-saved";

	/// <summary>
	/// 	The key of the result <c>_meta</c> of <c>inventor_question_state</c> that holds the state.
	/// </summary>
	public const string QuestionStateKey = "inventormcp/question-state";

	/// <summary>
	/// 	The key of the result <c>_meta</c> that names the Inventor process that did not respond to a confirmed call.
	/// </summary>
	public const string NotRespondingKey = "inventormcp/not-responding";

	private const string ResourceName = "TylerWarner.InventorMcp.Server.Panels.Panel.html";

	private static readonly Lazy<string> _html = new(ReadHtml);

	private static readonly JsonSerializerOptions _indented = new(ToolPipeline.ResultSerializerOptions) { WriteIndented = true };

	/// <summary>
	/// 	Says if a tool is only for a panel (this one or the viewer), so a model must not call it.
	/// </summary>
	public static bool IsAppOnly(string? tool) => tool is ConfirmTool or OpenSettingsTool or ChooseStartTool or QuestionStateTool || ModelViewer.IsAppOnly(tool);

	/// <summary>
	/// 	Says if the client shows MCP App panels.
	/// </summary>
	public static bool ClientShowsPanels(McpServer server) =>
		McpApps.GetUiCapability(server.ClientCapabilities) is { } capability
		&& (capability.MimeTypes?.Contains(McpApps.HtmlMimeType, StringComparer.OrdinalIgnoreCase) ?? true);

	/// <summary>
	/// 	Serves the panel, and gives the write tools, the read tools and the app-only tools their panel metadata.
	/// </summary>
	/// <param name="builder">
	/// 	The MCP server builder, after <see cref="ToolPipeline.WithInventorTools"/>.
	/// </param>
	/// <param name="settings">
	/// 	The safety settings.
	/// </param>
	/// <returns>
	/// 	The same builder.
	/// </returns>
	public static IMcpServerBuilder WithInventorPanels(this IMcpServerBuilder builder, SafetySettings settings)
	{
		_ = builder
			.WithMcpApps()
			.WithResources([typeof(ConfirmationPanel), typeof(ModelViewer)])
			// The app-only tools, and the viewer, stay out of the list of a client that shows no panel, so its model cannot
			// call them.
			.WithRequestFilters(filters => filters.AddListToolsFilter(next => async (context, cancellationToken) =>
			{
				ListToolsResult result = await next(context, cancellationToken).ConfigureAwait(false);

				if (ClientShowsPanels(context.Server) is false)
					result.Tools = [.. result.Tools.Where(static tool => IsAppOnly(tool.Name) is false && ModelViewer.NeedsPanels(tool.Name) is false)];

				return result;
			}));

		// After the library fills the collection, and after the read-only tool set removes its tools.
		_ = builder.Services.PostConfigure<McpServerOptions>(options =>
		{
			if (options.ToolCollection is not { } tools)
				return;

			foreach (McpServerTool tool in tools)
			{
				// A viewer tool has its own panel, so it gets neither the confirmation nor the notice.
				if (ModelViewer.SetToolUi(tool))
					continue;

				if (IsAppOnly(tool.ProtocolTool.Name))
					_ = McpApps.SetAppUi(tool, new McpUiToolMeta { ResourceUri = ResourceUri, Visibility = [McpUiToolVisibility.App] });
				// The start question shows in the panel. A start that asks nothing shows one line there.
				// The end by force asks with each setting.
				else if (tool.ProtocolTool.Name == StartTool || ToolPipeline.RunsAgainAfterAnswer(tool.ProtocolTool.Name))
					_ = McpApps.SetAppUi(tool, new McpUiToolMeta { ResourceUri = ResourceUri, Visibility = [McpUiToolVisibility.Model] });
				// Only the model calls a write tool. A panel that called one (ex. the viewer, which runs a script of Autodesk)
				// would get the token of the confirmation in the result.
				else if (settings.ConfirmWriteTools && ToolPipeline.IsWriteTool(tool.ProtocolTool))
					_ = McpApps.SetAppUi(tool, new McpUiToolMeta { ResourceUri = ResourceUri, Visibility = [McpUiToolVisibility.Model] });
				// A read tool shows the notice only while a problem exists. Desktop reads the panel from tools/list.
				else if (settings.Problems.Count > 0 && tool.ProtocolTool.Annotations?.ReadOnlyHint is true)
					_ = McpApps.SetAppUi(tool, new McpUiToolMeta { ResourceUri = ResourceUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App] });
			}
		});

		return builder;
	}

	/// <summary>
	/// 	The HTML of the panel.
	/// </summary>
	/// <returns>
	/// 	The resource, with a policy that lets the panel load nothing from outside.
	/// </returns>
	[McpServerResource(UriTemplate = ResourceUri, Name = "TylerWarner Inventor MCP panel", MimeType = McpApps.HtmlMimeType)]
	[Description("The panel that asks the user to confirm a write tool, and shows a settings problem.")]
	public static TextResourceContents Read() => new()
	{
		Uri = ResourceUri,
		MimeType = McpApps.HtmlMimeType,
		Text = _html.Value,
		Meta = new JsonObject
		{
			["ui"] = JsonSerializer.SerializeToNode(
				new McpUiResourceMeta
				{
					PrefersBorder = true,
					Csp = new McpUiResourceCsp { ConnectDomains = [], ResourceDomains = [], FrameDomains = [] }
				},
				McpApps.SerializerOptions)
		}
	};

	/// <summary>
	/// 	The question that the panel shows for a call.
	/// </summary>
	/// <param name="call">
	/// 	The call.
	/// </param>
	/// <param name="title">
	/// 	The title of the tool, or null.
	/// </param>
	/// <param name="pending">
	/// 	The token and the digest of the pending call.
	/// </param>
	/// <param name="canAlwaysAllow">
	/// 	True to show "Always allow".
	/// </param>
	/// <param name="unsavedDocument">
	/// 	The document with unsaved changes of the user, or null.
	/// </param>
	/// <param name="notResponding">
	/// 	The Inventor process, when the server asks to end it because a call of the panel hangs. Null when the model asks.
	/// </param>
	internal static JsonObject Question(
		CallToolRequestParams call,
		string? title,
		PendingToken pending,
		bool canAlwaysAllow,
		string? unsavedDocument = null,
		int? notResponding = null) => new()
		{
			["token"] = pending.Token,
			["digest"] = pending.Digest,
			["tool"] = call.Name,
			["title"] = title,
			// All of the arguments: the caller refuses a call that is too long to show (see ToolPipeline.TooLongToConfirm).
			["arguments"] = ToolPipeline.Visible(JsonSerializer.Serialize(call.Arguments ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal), _indented)),
			["discardsUnsavedChanges"] = ToolPipeline.DiscardsUnsavedChanges(call.Name, call.Arguments),
			["endsByForce"] = ToolPipeline.EndsByForce(call.Name, call.Arguments),
			["runsAgain"] = notResponding is null && ToolPipeline.RunsAgainAfterAnswer(call.Name),
			["canAlwaysAllow"] = canAlwaysAllow,
			["kind"] = unsavedDocument is null ? PendingConfirmations.WriteKind : PendingConfirmations.UnsavedChangesKind,
			["document"] = unsavedDocument,
			["notResponding"] = notResponding
		};

	/// <summary>
	/// 	The result of a write call that waits for the user's answer in the panel.
	/// </summary>
	/// <remarks>
	/// 	The token goes only in <c>_meta</c>, which the panel reads and the model does not see.
	/// </remarks>
	/// <param name="call">
	/// 	The write call.
	/// </param>
	/// <param name="title">
	/// 	The title of the tool, or null.
	/// </param>
	/// <param name="pending">
	/// 	The token and the digest of the pending call. The panel sends both back with the answer.
	/// </param>
	/// <param name="settings">
	/// 	The safety settings, for the banner.
	/// </param>
	/// <param name="canAlwaysAllow">
	/// 	True to show "Always allow" (see <see cref="AlwaysAllowList.CanAllow"/>).
	/// </param>
	/// <param name="unsavedDocument">
	/// 	The document with unsaved changes of the user, for a call of the kind
	/// 	<see cref="PendingConfirmations.UnsavedChangesKind"/>. Null for a write call.
	/// </param>
	/// <returns>
	/// 	The result.
	/// </returns>
	public static CallToolResult WaitingResult(CallToolRequestParams call, string? title, PendingToken pending, SafetySettings settings, bool canAlwaysAllow, string? unsavedDocument = null)
	{
		JsonObject meta = new()
		{
			["ui"] = JsonSerializer.SerializeToNode(new McpUiToolMeta { ResourceUri = ResourceUri }, McpApps.SerializerOptions),
			[ConfirmationKey] = Question(call, title, pending, canAlwaysAllow, unsavedDocument)
		};

		string message = unsavedDocument is null
			? $"The user must confirm {call.Name} in the panel under this call. Nothing changed yet. "
			: $"{unsavedDocument} has unsaved changes that the user made, so the user must allow {call.Name} to change it in the panel under this call. Nothing changed yet. ";

		// The model tells the user which button to click, so the text names only the buttons that the panel shows.
		string allowButtons = canAlwaysAllow ? "Allow Once or Always Allow" : "Allow Once";

		if (ToolPipeline.EndsByForce(call.Name, call.Arguments))
			allowButtons = "End Inventor";

		string next = ToolPipeline.RunsAgainAfterAnswer(call.Name)
			? $"Tell the user to answer in the panel, and stop. When the user clicks {allowButtons}, a message comes to you from the panel. " +
				$"Then call {call.Name} again with the same arguments, which runs it. Do not call it before the answer."
			: $"Tell the user to answer in the panel, and stop. The panel runs the call when the user clicks {allowButtons}, and shows the result. " +
				"After the answer, a message with it can come to you from the panel, so the user does not have to tell you. " +
				"Do not call the tool again for the same change. When you get the answer, check the result with a read tool (ex. inventor_health).";

		if (SettingsMeta(settings) is { } settingsMeta)
			meta[SettingsKey] = settingsMeta;

		return new CallToolResult
		{
			Content =
			[
				new TextContentBlock
				{
					Text = JsonSerializer.Serialize(
						new
						{
							status = "waiting-for-user",
							message = message + next
						},
						ToolPipeline.ResultSerializerOptions)
				}
			],
			Meta = meta
		};
	}

	/// <summary>
	/// 	The result of <c>inventor_start</c> that waits for the user to choose the window in the panel.
	/// </summary>
	/// <remarks>
	/// 	The token goes only in <c>_meta</c>, which the panel reads and the model does not see.
	/// </remarks>
	/// <param name="pending">
	/// 	The token and the digest of the question. The panel sends both back with the answer.
	/// </param>
	/// <param name="canRemember">
	/// 	True to show "Remember my choice": false when a variable of the client entry sets the mode, which wins over the file.
	/// </param>
	/// <returns>
	/// 	The result.
	/// </returns>
	public static CallToolResult StartChoiceResult(PendingToken pending, bool canRemember) => new()
	{
		Content =
		[
			new TextContentBlock
			{
				Text = JsonSerializer.Serialize(
					new
					{
						status = "waiting-for-user",
						message = "Inventor is not running. The user chooses in the panel under this call if Inventor starts with its window or hidden. " +
							"Nothing was started yet. Tell the user to choose in the panel, and stop. A message with the choice comes to you from the panel. " +
							"Then call inventor_start again with hidden set to that choice. If the user chooses not to start Inventor, do not start it."
					},
					ToolPipeline.ResultSerializerOptions)
			}
		],
		Meta = new JsonObject
		{
			["ui"] = JsonSerializer.SerializeToNode(new McpUiToolMeta { ResourceUri = ResourceUri }, McpApps.SerializerOptions),
			[StartChoiceKey] = new JsonObject
			{
				["token"] = pending.Token,
				["digest"] = pending.Digest,
				["canRemember"] = canRemember
			}
		}
	};

	/// <summary>
	/// 	Adds the settings banner to the result of a read tool while a problem exists.
	/// </summary>
	/// <param name="result">
	/// 	The result of the tool.
	/// </param>
	/// <param name="settings">
	/// 	The safety settings.
	/// </param>
	public static void AddNotice(CallToolResult result, SafetySettings settings)
	{
		if (SettingsMeta(settings) is not { } settingsMeta)
			return;

		result.Meta ??= [];
		result.Meta["ui"] ??= JsonSerializer.SerializeToNode(new McpUiToolMeta { ResourceUri = ResourceUri }, McpApps.SerializerOptions);
		result.Meta[SettingsKey] = settingsMeta;
	}

	private static JsonObject? SettingsMeta(SafetySettings settings) => settings.Problems.Count == 0
		? null
		: new JsonObject
		{
			["problems"] = new JsonArray([.. settings.Problems.Select(static problem => (JsonNode?)JsonValue.Create(problem))]),
			// The panel shows the file. Open File asks the server, which knows the full path.
			["file"] = SafetySettings.LocalFileDisplayPath,
			["canOpenFile"] = settings.LocalFileProblem && settings.PolicyProblem is false,
			["policy"] = settings.PolicyProblem
		};

	private static string ReadHtml()
	{
		using Stream stream = typeof(ConfirmationPanel).Assembly.GetManifestResourceStream(ResourceName)
			?? throw new InvalidOperationException("The embedded panel is missing. The target BuildPanel builds it from Source/TylerWarner.InventorMcp.UI.");

		using StreamReader reader = new(stream);

		return reader.ReadToEnd();
	}
}
