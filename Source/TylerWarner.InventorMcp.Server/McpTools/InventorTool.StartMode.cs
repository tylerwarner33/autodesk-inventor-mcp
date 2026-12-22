using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	The field of the start question that holds the window choice.
	/// </summary>
	private const string WindowField = "window";

	/// <summary>
	/// 	The field of the start question that saves the choice.
	/// </summary>
	private const string RememberField = "remember";

	/// <summary>
	/// 	The answer of the panel that starts nothing.
	/// </summary>
	private const string CancelAnswer = "cancel";

	/// <summary>
	/// 	Decides if a new Inventor starts hidden, when the call does not set <c>hidden</c>.
	/// </summary>
	/// <remarks>
	/// 	With <see cref="StartMode.Ask"/> the user answers: through elicitation when the client can show a form, in the
	/// 	panel when the client shows MCP Apps (Claude Desktop chat), else through the model. The panel does not start
	/// 	Inventor itself: Claude Desktop sends its calls to a second server process, which would then own the Inventor (the
	/// 	end-of-session cleanup and <c>inventor_window</c> follow the process that started it). So the panel sends the
	/// 	choice to the chat, and the model calls <c>inventor_start</c> again with <c>hidden</c>.
	/// 	Esc and a run with no person (ex. <c>claude -p</c>) both send cancel. Esc starts nothing. A run with no person starts
	/// 	hidden, only when <see cref="ClientSession"/> is certain. The question goes out in each case, because a hook of
	/// 	the client can answer it.
	/// </remarks>
	/// <returns>
	/// 	The choice, or a result to return in place of the start.
	/// </returns>
	private static async Task<StartChoice> ChooseStartModeAsync(
		RequestContext<CallToolRequestParams> context,
		SafetySettings settings,
		StartModeSetting setting,
		CancellationToken cancellationToken)
	{
		if (setting.Mode is not StartMode.Ask)
			return new StartChoice(setting.Mode is StartMode.Hidden, setting.Source);

		if (ToolPipeline.CanAskUser(context.Server))
			return await AskStartModeAsync(context, CanRememberStartMode(settings), cancellationToken).ConfigureAwait(false);

		if (ConfirmationPanel.ClientShowsPanels(context.Server) && context.Services?.GetService<PendingConfirmations>() is { } confirmations)
		{
			PendingToken pending = confirmations.Add(ConfirmationPanel.StartTool, context.Params?.Arguments, releaseYear: null, processId: null, PendingConfirmations.StartModeKind);

			return StartChoice.Return(ConfirmationPanel.StartChoiceResult(pending, CanRememberStartMode(settings)));
		}

		return StartChoice.Return(new
		{
			error = "start-mode-required",
			message = "Inventor is not running, and the user's setting \"startMode\" is \"ask\", but this client cannot show a question. " +
				"Ask the user: start Inventor with its window, so you work together in it, or hidden, in a separate Inventor with no window " +
				"that only this session uses. Then call inventor_start again with hidden set to their answer. Nothing was started.",
			setting = SafetySettings.StartModeKey,
			file = SafetySettings.LocalFileDisplayPath
		});
	}

	/// <summary>
	/// 	Reads the mode that applies now, from the file that "Remember my choice" writes.
	/// </summary>
	private static StartModeSetting CurrentStartMode(RequestContext<CallToolRequestParams> context, SafetySettings settings) =>
		StartMode.Current(settings, context.Services?.GetService<AlwaysAllowList>()?.FilePath ?? SafetySettings.LocalFilePath);

	/// <summary>
	/// 	Asks the user through elicitation, the same way as the confirmation of a write tool.
	/// </summary>
	/// <param name="canRemember">
	/// 	False when a saved choice would not apply (see <see cref="CanRememberStartMode"/>).
	/// </param>
	private static async Task<StartChoice> AskStartModeAsync(RequestContext<CallToolRequestParams> context, bool canRemember, CancellationToken cancellationToken)
	{
		ElicitResult answer;
		long asked = Stopwatch.GetTimestamp();

		try
		{
			answer = await context.Server.ElicitAsync(StartModeForm(canRemember), cancellationToken).ConfigureAwait(false);
		}
		catch (McpException)
		{
			return StartChoice.Return(new
			{
				error = "start-mode-required",
				message = "The question about the Inventor window got no answer from the client. Ask the user: start Inventor with its window, " +
					"or hidden. Then call inventor_start again with hidden set to their answer. Nothing was started."
			});
		}

		if (string.Equals(answer.Action, "cancel", StringComparison.Ordinal)
			&& context.Services?.GetService<ClientSession>()?.ClosedWithNoPerson(Stopwatch.GetElapsedTime(asked)) is true)
		{
			return new StartChoice(Hidden: true, StartMode.FromNoPerson);
		}

		if (answer.IsAccepted is false)
		{
			return StartChoice.Return(string.Equals(answer.Action, "decline", StringComparison.Ordinal)
				? new { status = "canceled", message = "The user chose not to start Inventor. Nothing was started. Do not start it another way." }
				: new
				{
					error = "start-mode-required",
					message = "The question about the Inventor window closed with no answer. Nothing was started. When a person is in this chat, they " +
						"closed the question: ask them if and how to start Inventor, and do not start it before they answer. In a run with " +
						"no person to ask (ex. claude -p), call inventor_start again with hidden set to true."
				});
		}

		string? window = answer.Content?.TryGetValue(WindowField, out JsonElement value) is true && value.ValueKind is JsonValueKind.String
			? StartMode.Parse(value.GetString())
			: null;

		if (window is not (StartMode.Visible or StartMode.Hidden))
			return StartChoice.Return(new { error = "answer-not-valid", message = "The answer has no window choice. Nothing was started. Ask the user again." });

		bool remember = canRemember && answer.Content?.TryGetValue(RememberField, out JsonElement rememberValue) is true && rememberValue.ValueKind is JsonValueKind.True;

		return new StartChoice(window is StartMode.Hidden, StartMode.FromAnswer)
		{
			Saved = remember ? SaveStartMode(context.Services?.GetService<AlwaysAllowList>(), window).Note : null
		};
	}

	/// <summary>
	/// 	Saves a remembered choice, and says what happened, for the result.
	/// </summary>
	/// <returns>
	/// 	True when the file holds the mode now, and the text for the result.
	/// </returns>
	private static (bool Saved, string Note) SaveStartMode(AlwaysAllowList? list, string mode)
	{
		string? problem = list is null ? "The server has no settings file for this answer." : list.SaveStartMode(mode);

		return problem is null
			? (true, $"The choice was saved: \"{SafetySettings.StartModeKey}\" is \"{mode}\" in {SafetySettings.LocalFileDisplayPath}. Set it to \"{StartMode.Ask}\" to be asked again.")
			: (false, $"The choice was not saved: {problem}");
	}

	/// <summary>
	/// 	Records the choice of the user in the start panel, and saves it when the user asked for that.
	/// </summary>
	/// <remarks>
	/// 	Only the panel calls it. The tool is app-only, so Claude Desktop hides it from the model, and the server hides it
	/// 	from a client that shows no panel. It starts nothing: see <see cref="ChooseStartModeAsync"/>. The token makes sure
	/// 	that the answer is for a question that this server asked, one time.
	/// </remarks>
	[McpServerTool(Name = ConfirmationPanel.ChooseStartTool, Title = "Answer the start question", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
	[Description("Only the start panel calls this tool, with the answer of the user. A model must never call it.")]
	public static CallToolResult ChooseStart(
		PendingConfirmations confirmations,
		SafetySettings settings,
		RequestContext<CallToolRequestParams> context,
		[Description("The token of the question, from the panel.")]
		string token,
		[Description("The digest of the question, from the panel.")]
		string digest,
		[Description("visible, hidden or cancel.")]
		string answer,
		[Description("True to save the choice as the user's start mode.")]
		bool remember = false)
	{
		string? window = StartMode.Parse(answer);

		if (window is not (StartMode.Visible or StartMode.Hidden) && string.Equals(answer, CancelAnswer, StringComparison.Ordinal) is false)
			return PanelFailure("answer-not-valid", "The answer must be visible, hidden or cancel. Nothing changed.");

		if (confirmations.Take(token, digest) is not { Kind: PendingConfirmations.StartModeKind })
			return PanelFailure("token-not-valid", "This question was already answered, or it expired. Nothing changed by this answer. Ask Claude to start Inventor again.");

		if (window is null)
		{
			confirmations.RecordAnswer(token, CancelAnswer);

			return PanelText(new { canceled = true, message = "Nothing was started." });
		}

		(bool Saved, string Note)? saved = remember && CanRememberStartMode(settings)
			? SaveStartMode(context.Services?.GetService<AlwaysAllowList>(), window)
			: null;

		confirmations.RecordAnswer(token, window, saved?.Saved is true);

		CallToolResult result = PanelText(new { window, saved = saved?.Note });
		result.Meta = new System.Text.Json.Nodes.JsonObject
		{
			[ConfirmationPanel.StartSavedKey] = saved?.Saved is true
		};

		return result;
	}

	/// <summary>
	/// 	True when a saved choice would apply: the variable of the client entry wins over the file.
	/// </summary>
	private static bool CanRememberStartMode(SafetySettings settings) => settings.VariableStartMode is null;

	private static ElicitRequestParams StartModeForm(bool canRemember)
	{
		Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition> properties = new(StringComparer.Ordinal)
		{
			// Claude Code cuts a title that is longer than about 45 characters.
			[WindowField] = new ElicitRequestParams.TitledSingleSelectEnumSchema
			{
				Title = "Inventor window",
				OneOf =
				[
					new ElicitRequestParams.EnumSchemaOption { Const = StartMode.Visible, Title = "Show it: we work together in Inventor" },
					new ElicitRequestParams.EnumSchemaOption { Const = StartMode.Hidden, Title = "Hidden: Claude works in its own Inventor" }
				]
			}
		};

		if (canRemember)
		{
			properties[RememberField] = new ElicitRequestParams.BooleanSchema
			{
				Title = "Remember my choice",
				Default = false
			};
		}

		return new ElicitRequestParams
		{
			Message = "Inventor is not running. How should it start?",
			RequestedSchema = new ElicitRequestParams.RequestSchema
			{
				Properties = properties,
				Required = [WindowField]
			}
		};
	}

	/// <summary>
	/// 	The text for the result of a start, about the window and where the choice came from.
	/// </summary>
	private static string WindowNote(bool hidden, string source, string? saved, string? releaseNote)
	{
		string note = hidden
			? $"Inventor runs hidden ({source}): a separate Inventor with no window, for this session only. inventor_window shows its window. " +
				"It closes when this session ends, unless a document has unsaved changes."
			: $"Inventor runs with its window ({source}).";

		// The user learns that the other mode exists, one time, when nothing asked them.
		if (hidden is false && source is not (StartMode.FromAnswer or StartMode.FromArgument))
			note += " Tell the user one time that Inventor can also start hidden, in the background, when they ask for it.";

		return string.Join(' ', new[] { note, saved, releaseNote }.Where(static text => text is not null));
	}

	/// <summary>
	/// 	The window choice of a start, or the result that takes the place of the start.
	/// </summary>
	/// <param name="Hidden">
	/// 	True to start hidden. Null with <see cref="Result"/>.
	/// </param>
	/// <param name="Source">
	/// 	Where the choice comes from, for the result.
	/// </param>
	private sealed record StartChoice(bool? Hidden, string Source)
	{
		/// <summary>
		/// 	What a remembered choice did, or null.
		/// </summary>
		public string? Saved { get; init; }

		/// <summary>
		/// 	The result to return in place of the start, or null to start.
		/// </summary>
		public object? Result { get; init; }

		public static StartChoice Return(object result) => new(null, string.Empty) { Result = result };
	}
}
