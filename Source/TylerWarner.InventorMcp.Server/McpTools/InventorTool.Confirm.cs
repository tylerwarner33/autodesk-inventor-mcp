using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	The recorded answer of an allowed call that then asked about the unsaved changes of the user.
	/// </summary>
	private const string SecondQuestionAnswer = "second-question";

	/// <summary>
	/// 	How long the panel waits for the process that ends the Inventor. That process waits 10 s for a sign of work, and up
	/// 	to 30 s for the end.
	/// </summary>
	private static readonly TimeSpan _endWaitLimit = TimeSpan.FromSeconds(60);

	/// <summary>
	/// 	Runs or drops a write call with the answer that the user gave in the confirmation panel.
	/// </summary>
	/// <remarks>
	/// 	Only the panel calls it. The tool is app-only, so Claude Desktop hides it from the model, and the server hides it
	/// 	from a client that shows no panel. The token is in the result <c>_meta</c> of the write call, which the model does
	/// 	not see. The digest binds the answer to the call that the panel showed. The call runs in this process, which can be
	/// 	a different process than the one that got the write call. See <see cref="PendingConfirmations"/>.
	/// 	"Always allow" adds the tool to the user's settings file before the call runs (see <see cref="AlwaysAllowList"/>),
	/// 	and leaves a grant, so the process of the model trusts the new entry.
	/// 	For a call of the kind <see cref="PendingConfirmations.UnsavedChangesKind"/>, it lets each tool change a document
	/// 	with unsaved changes of the user. The result <c>_meta</c> tells the panel if that worked. A write call that finds
	/// 	unsaved changes of the user gives the panel a second question in its result (see
	/// 	<see cref="ToolPipeline.UnsavedChangesAsync"/>).
	/// </remarks>
	[McpServerTool(Name = ConfirmationPanel.ConfirmTool, Title = "Answer a confirmation", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
	[Description("Only the confirmation panel calls this tool, with the answer of the user. A model must never call it.")]
	public static async Task<CallToolResult> ConfirmAsync(
		RequestContext<CallToolRequestParams> context,
		PendingConfirmations confirmations,
		ReleaseSelection selection,
		SafetySettings settings,
		[Description("The token of the pending call, from the panel.")]
		string token,
		[Description("allow, always-allow or deny.")]
		string answer,
		[Description("The digest of the pending call, from the panel.")]
		string digest,
		CancellationToken cancellationToken)
	{
		bool alwaysAllow = string.Equals(answer, "always-allow", StringComparison.Ordinal);
		bool allow = alwaysAllow || string.Equals(answer, "allow", StringComparison.Ordinal);

		if (allow is false && string.Equals(answer, "deny", StringComparison.Ordinal) is false)
			return PanelFailure("answer-not-valid", "The answer must be allow, always-allow or deny. Nothing changed.");

		// A start question is no call to run: only inventor_choose_start answers it.
		if (confirmations.Take(token, digest) is not { Kind: not PendingConfirmations.StartModeKind } call)
			return PanelFailure("token-not-valid", "This call was already answered, or it expired. Nothing changed by this answer. A panel that shows again after a restart of the chat can show a call that you answered before. If the call expired and you still want the change, ask Claude to make it again.");

		confirmations.RecordAnswer(token, answer);

		// The end by force asks each time.
		alwaysAllow = alwaysAllow && ToolPipeline.EndsByForce(call.Tool, call.Arguments) is false;

		if (allow is false)
			return PanelText(new { denied = call.Tool, message = "The user denied the call. Nothing changed." });

		if (context.Server.ServerOptions.ToolCollection?.FirstOrDefault(tool => string.Equals(tool.ProtocolTool.Name, call.Tool, StringComparison.Ordinal)) is not { } target
			|| ConfirmationPanel.IsAppOnly(call.Tool))
		{
			return PanelFailure("tool-not-found", $"The tool {call.Tool} is not available. Nothing changed.");
		}

		// The release of the session of the model, because this process can have no choice of its own.
		if (call.ReleaseYear is { } year)
		{
			if (call.ProcessId is { } processId)
				selection.ChooseProcess(year, processId);
			else
				selection.Choose(year);
		}

		RequestContext<CallToolRequestParams> targetContext = new(context.Server, context.JsonRpcRequest, new CallToolRequestParams { Name = call.Tool, Arguments = call.Arguments })
		{
			Services = context.Services,
			MatchedPrimitive = target
		};

		bool unsavedChanges = string.Equals(call.Kind, PendingConfirmations.UnsavedChangesKind, StringComparison.Ordinal);

		// Saved before the call runs: the answer is about the tool, or about each document with unsaved changes of the
		// user, not about the result of this one call.
		string? saveProblem = null;

		if (alwaysAllow)
		{
			AlwaysAllowList? list = context.Services?.GetService<AlwaysAllowList>();

			saveProblem = list is null
				? "The server has no settings file for this answer."
				: unsavedChanges ? list.AllowUnsavedChanges() : list.Add(call.Tool);

			// The process of the model trusts the new entry only with the token that it gave.
			if (saveProblem is null)
			{
				confirmations.Grant(token);
				confirmations.RecordAnswer(token, answer, saved: true);
			}
		}

		// The process of the model owns the Inventor, so it runs the call. A saved "Always allow" needs no approval.
		string? firstToken = confirmations.FirstTokenOf(token);
		bool endsInOwner = firstToken is not null && ToolPipeline.EndsByForce(call.Tool, call.Arguments);
		bool runsAgain = endsInOwner is false && ToolPipeline.RunsAgainAfterAnswer(call.Tool);

		// The question about unsaved changes comes from this process, and the process of the model knows only the first token.
		string ownerToken = firstToken ?? token;

		if (runsAgain && (alwaysAllow is false || saveProblem is not null))
			confirmations.Approve(token, call.Tool, call.Arguments);

		async Task<CallToolResult> RunAsync() => endsInOwner
			? await EndInOwnerAsync(confirmations, context.Services!.GetRequiredService<TimeProvider>(), ownerToken, call.ProcessId!.Value, cancellationToken).ConfigureAwait(false)
			: runsAgain
			? PanelText(new { allowed = call.Tool, message = $"The user allowed the call. It did not run yet: call {call.Tool} again with the same arguments." })
			: ToolPipeline.MarkFailure(await target.InvokeAsync(targetContext, cancellationToken).ConfigureAwait(false), call.Tool);

		CallToolResult result;
		bool failed = true;
		int? notResponding = null;
		string? nextQuestion = null;
		confirmations.StartRun(token);

		try
		{
			result = await RunAsync().ConfigureAwait(false);

			if (unsavedChanges is false)
				result = await ToolPipeline.UnsavedChangesAsync(targetContext, settings, result, RunAsync, cancellationToken, ownerToken, call.CanEnd).ConfigureAwait(false);

			// A panel that shows again gets the second question from the state of the first one.
			if (result.Meta?.ContainsKey(ConfirmationPanel.ConfirmationKey) is true)
				confirmations.RecordAnswer(token, SecondQuestionAnswer, saved: alwaysAllow && saveProblem is null);

			failed = result.IsError is true;

			// The process of the model does not see this call, so it learns here that Inventor hangs.
			if (failed && endsInOwner is false && context.Services?.GetService<BridgeClient>()?.NotRespondingProcessId is int hung)
			{
				notResponding = hung;
				confirmations.RecordNotResponding(ownerToken, hung);
				result.Meta ??= [];
				result.Meta[ConfirmationPanel.NotRespondingKey] = hung;

				if (call.CanEnd && call.ProcessId == hung)
					result.Meta[ConfirmationPanel.ConfirmationKey] = EndQuestion(context, confirmations, ownerToken, call.ReleaseYear, hung);
			}

			nextQuestion = result.Meta?[ConfirmationPanel.ConfirmationKey]?.ToJsonString();
		}
		finally
		{
			confirmations.EndRun(token, failed, notResponding, nextQuestion);
		}

		if (alwaysAllow)
		{
			result.Meta ??= [];
			result.Meta[ConfirmationPanel.AlwaysAllowKey] = new JsonObject
			{
				["tool"] = call.Tool,
				["kind"] = call.Kind,
				["saved"] = saveProblem is null,
				["message"] = saveProblem
			};
		}

		return result;
	}

	/// <summary>
	/// 	Asks the process that started the Inventor to end it, and waits for the result.
	/// </summary>
	private static async Task<CallToolResult> EndInOwnerAsync(PendingConfirmations confirmations, TimeProvider time, string firstToken, int processId, CancellationToken cancellationToken)
	{
		long began = time.GetTimestamp();
		confirmations.RequestEnd(firstToken, processId);

		try
		{
			while (time.GetElapsedTime(began) < _endWaitLimit)
			{
				if (confirmations.ReadEndResult(firstToken) is { } json)
					return ToolPipeline.MarkFailure(new CallToolResult { Content = [new TextContentBlock { Text = json }] });

				await Task.Delay(TimeSpan.FromMilliseconds(500), time, cancellationToken).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException)
		{
			_ = confirmations.WithdrawEnd(firstToken);
			throw;
		}

		return confirmations.WithdrawEnd(firstToken)
			? PanelFailure("not-ended", $"The server that started the Inventor process {processId} did not answer. Nothing was ended. End that Inventor.exe in Task Manager (tab Details, column PID).")
			: PanelFailure("end-not-known", $"The server did not say if the Inventor process {processId} ended. Look in Task Manager (tab Details, column PID).");
	}

	/// <summary>
	/// 	The question to end the Inventor that a call of the panel hangs in. The process of the model started that Inventor,
	/// 	so it does the end (see <see cref="HungInventorEnder"/>).
	/// </summary>
	private static JsonObject EndQuestion(RequestContext<CallToolRequestParams> context, PendingConfirmations confirmations, string firstToken, int? releaseYear, int processId)
	{
		CallToolRequestParams stop = new()
		{
			Name = ToolPipeline.StopTool,
			Arguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
			{
				["processId"] = JsonSerializer.SerializeToElement(processId),
				[ToolPipeline.EndNotRespondingArgument] = JsonSerializer.SerializeToElement(value: true)
			}
		};

		string? title = context.Server.ServerOptions.ToolCollection?
			.FirstOrDefault(static tool => string.Equals(tool.ProtocolTool.Name, ToolPipeline.StopTool, StringComparison.Ordinal))?.ProtocolTool.Title;
		PendingToken pending = confirmations.Add(stop.Name, stop.Arguments, releaseYear, processId, firstToken: firstToken);

		return ConfirmationPanel.Question(stop, title, pending, canAlwaysAllow: false, notResponding: processId);
	}

	/// <summary>
	/// 	Opens the user's settings file in its default app.
	/// </summary>
	/// <remarks>
	/// 	Only the panel calls it. It takes no path: it opens only <see cref="SafetySettings.LocalFilePath"/>.
	/// </remarks>
	[McpServerTool(Name = ConfirmationPanel.OpenSettingsTool, Title = "Open the settings file", ReadOnly = true, OpenWorld = false)]
	[Description("Only the settings panel calls this tool. A model must never call it.")]
	public static CallToolResult OpenSettings()
	{
		string path = SafetySettings.LocalFilePath;

		if (File.Exists(path) is false)
			return PanelFailure("file-not-found", $"{SafetySettings.LocalFileDisplayPath} does not exist.");

		using Process? process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

		return PanelText(new { opened = SafetySettings.LocalFileDisplayPath, message = "After you save the file, restart Claude." });
	}

	/// <summary>
	/// 	Tells a panel if its question still waits for the user, and what the user answered.
	/// </summary>
	/// <remarks>
	/// 	Only the panel calls it, each time it shows a question: Claude Desktop builds the panel again from the first result
	/// 	when the user comes back to the chat, also while a confirmed call runs. It runs no call, and does not use the token
	/// 	up. With <paramref name="claimMessage"/>, it gives one page the right to send the message to the model (see
	/// 	<see cref="PendingConfirmations.ClaimMessage"/>).
	/// </remarks>
	[McpServerTool(Name = ConfirmationPanel.QuestionStateTool, Title = "Read the state of a question", ReadOnly = true, OpenWorld = false)]
	[Description("Only a panel calls this tool, to show if its question was answered. A model must never call it.")]
	public static CallToolResult ReadQuestionState(
		PendingConfirmations confirmations,
		TimeProvider time,
		[Description("The token of the question, from the panel.")]
		string token,
		[Description("True when the panel wants to tell the model how the call ended.")]
		bool claimMessage = false)
	{
		QuestionState state = confirmations.StateOf(token);
		ConfirmedRun? run = confirmations.RunOf(token);
		CallToolResult result = PanelText(new { waiting = state.IsWaiting, answer = state.Answer });
		result.Meta = new JsonObject
		{
			[ConfirmationPanel.QuestionStateKey] = new JsonObject
			{
				["waiting"] = state.IsWaiting,
				["answer"] = state.Answer,
				["saved"] = state.Saved,
				["runningSeconds"] = run is { Ended: null } ? (int)(time.GetUtcNow() - run.Started).TotalSeconds : null,
				["ended"] = run is { Ended: not null },
				["failed"] = run?.Failed is true,
				["notResponding"] = run?.NotResponding,
				["nextQuestion"] = run?.NextQuestion is { } question ? JsonNode.Parse(question) : null,
				["messageClaimed"] = claimMessage && confirmations.ClaimMessage(token)
			}
		};

		return result;
	}

	private static CallToolResult PanelFailure(string error, string message) => new()
	{
		Content = [new TextContentBlock { Text = JsonSerializer.Serialize(new { error, message }, ToolPipeline.ResultSerializerOptions) }],
		IsError = true
	};

	private static CallToolResult PanelText(object payload) => new()
	{
		Content = [new TextContentBlock { Text = JsonSerializer.Serialize(payload, ToolPipeline.ResultSerializerOptions) }]
	};
}
