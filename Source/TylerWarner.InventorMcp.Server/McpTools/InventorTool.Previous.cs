using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol.Protocol;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <remarks>
/// 	A session uses one Inventor. When it moves to another one, no user can see the hidden Inventor that it leaves, so
/// 	<c>inventor_start</c> and <c>inventor_use_release</c> close it.
/// 	See <c>Docs/Architecture.md</c>, "A session closes the hidden Inventor that it leaves".
/// </remarks>
internal static partial class InventorTool
{
	/// <summary>
	/// 	The description of the argument that keeps the hidden Inventors open.
	/// </summary>
	private const string KeepPreviousDescription =
		"True to keep the hidden Inventor that this session used before open, only when the user wants to work with both (ex. to compare two releases). " +
		"It applies to this call only, so set it on each switch between them. Default false: it closes, unless a document in it has unsaved changes.";

	/// <summary>
	/// 	The status of a start whose session moved to another Inventor during the wait.
	/// </summary>
	private const string SessionMovedStatus = "session-moved";

	/// <summary>
	/// 	The longest time for the close of all previous Inventors in one call.
	/// </summary>
	/// <remarks>
	/// 	It comes after <see cref="_startWaitLimit"/> in the same call, and both together must stay under 60 s, a common
	/// 	limit of a client for one call.
	/// </remarks>
	private static readonly TimeSpan _closePreviousLimit = TimeSpan.FromSeconds(8);

	/// <summary>
	/// 	The part of <see cref="_closePreviousLimit"/> that stays for the answer of an Inventor that quits at the last moment.
	/// </summary>
	private static readonly TimeSpan _quitAnswerMargin = TimeSpan.FromSeconds(1);

	/// <summary>
	/// 	Why an Inventor that got the request to quit too late stays open.
	/// </summary>
	private const string TooBusyToClose =
		"It was busy (ex. it still loads), so it did not close in time, and it ignores this request later. To try again, call inventor_use_release again for the Inventor in use.";

	/// <summary>
	/// 	Lets one switch and its close run at a time, so a parallel switch cannot choose an Inventor that closes.
	/// </summary>
	private static readonly SemaphoreSlim _switchGate = new(1, 1);

	/// <summary>
	/// 	Quits an Inventor that no user can see and that has no unsaved changes.
	/// </summary>
	/// <remarks>
	/// 	In one snippet, so no document can change between the check and the quit.
	/// 	A busy Inventor runs the snippet later, also after this server stopped the wait and told that Inventor stays open.
	/// 	So the snippet checks the deadline itself, just before the quit. Both processes use the clock of this PC.
	/// </remarks>
	/// <param name="deadline">
	/// 	The time in UTC after which the snippet does not quit.
	/// </param>
	/// <returns>
	/// 	The code.
	/// </returns>
	internal static string QuitUnlessNeededSnippet(DateTime deadline) => $$"""
		var dirty = Application.Documents.OfType<Document>()
			.Where(document => document.Dirty)
			.Select(document => string.IsNullOrEmpty(document.FullFileName) ? document.DisplayName : document.FullFileName)
			.ToList();
		string state = dirty.Count > 0 ? "unsaved-changes" : Application.Visible ? "in-view" : "closed";
		if (state == "closed" && System.DateTime.UtcNow.Ticks > {{deadline.Ticks.ToString(CultureInfo.InvariantCulture)}}L) state = "too-late";
		if (state == "closed") Application.Quit();
		return System.Text.Json.JsonSerializer.Serialize(new { state, dirty });
		""";

	/// <summary>
	/// 	Finds the hidden Inventors that this server started, and that the session does not use.
	/// </summary>
	/// <param name="selection">
	/// 	The selection of the session.
	/// </param>
	/// <param name="started">
	/// 	The Inventors that this server started.
	/// </param>
	/// <param name="inUse">
	/// 	The process that the session uses.
	/// </param>
	/// <returns>
	/// 	The processes that host a bridge.
	/// </returns>
	internal static IReadOnlyList<PipeInstance> PreviousInventors(ReleaseSelection selection, StartedInventors started, int inUse) =>
		[.. selection.RunningInstances().Where(instance =>
			instance.IsAutomation
			&& instance.ProcessId != inUse
			&& started.Contains(instance.ProcessId))];

	/// <summary>
	/// 	Finds the hidden Inventors that this server started, that the session does not use, and that host no bridge.
	/// </summary>
	/// <remarks>
	/// 	Such an Inventor still loads, or its add-in did not load. Its unsaved changes cannot be read, so it is only reported.
	/// </remarks>
	/// <param name="selection">
	/// 	The selection of the session.
	/// </param>
	/// <param name="started">
	/// 	The Inventors that this server started.
	/// </param>
	/// <param name="inUse">
	/// 	The process that the session uses.
	/// </param>
	/// <returns>
	/// 	The process ids.
	/// </returns>
	internal static IReadOnlyList<int> PreviousWithoutBridge(ReleaseSelection selection, StartedInventors started, int inUse)
	{
		HashSet<int> hosting = [.. selection.RunningInstances().Select(static instance => instance.ProcessId)];

		return [.. started.Running().Where(processId =>
			processId != inUse
			&& hosting.Contains(processId) is false
			&& started.IsClosing(processId) is false
			&& selection.IsAutomation(processId))];
	}

	/// <summary>
	/// 	Closes the hidden Inventors that the session left, and adds what happened to the result of the tool.
	/// </summary>
	/// <remarks>
	/// 	It runs after the switch, and the caller holds <see cref="_switchGate"/>. A switch that failed, or a new Inventor
	/// 	that still loads, closes nothing, so the session never ends with no Inventor.
	/// </remarks>
	/// <param name="result">
	/// 	The result of the tool that can have changed the Inventor of the session.
	/// </param>
	/// <param name="bridge">
	/// 	The connection of the session.
	/// </param>
	/// <param name="selection">
	/// 	The selection of the session.
	/// </param>
	/// <param name="started">
	/// 	The Inventors that this server started.
	/// </param>
	/// <param name="previous">
	/// 	The connection for the close.
	/// </param>
	/// <param name="keepPrevious">
	/// 	True to close nothing in this call.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the call.
	/// </param>
	/// <returns>
	/// 	The result, with <c>previousInventors</c> when the session left one.
	/// </returns>
	internal static async Task<object> ClosePreviousAsync(
		object result,
		BridgeClient bridge,
		ReleaseSelection selection,
		StartedInventors started,
		PreviousInventorBridge previous,
		bool keepPrevious,
		CancellationToken cancellationToken)
	{
		// A failed switch can leave the connection to another Inventor open, ex. one that another program took.
		if (keepPrevious || result is CallToolResult || bridge.IsConnectedToChoice is false || bridge.InventorProcessId is not int inUse)
			return result;

		if (JsonSerializer.SerializeToNode(result, ToolPipeline.ResultSerializerOptions) is not JsonObject json || json.ContainsKey("error"))
			return result;

		// The call that moved the session closed the Inventor that it left. The result of this start tells how to use the
		// new Inventor, so this start must not close it.
		if (json["status"]?.GetValue<string>() == SessionMovedStatus)
		{
			if (json["processId"]?.GetValue<int>() is not int newProcess || started.IsClosing(newProcess) is false)
				return result;

			json["message"] = $"The Inventor process {newProcess}, which this call started, closes, because another call moved the session to a different Inventor. " +
				"Do not use it. If the user wants to work with both, call inventor_start again with keepPrevious true.";

			return json;
		}

		List<object> outcomes = [.. PreviousWithoutBridge(selection, started, inUse).Select(DescribeWithoutBridge)];
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		limit.CancelAfter(_closePreviousLimit);
		DateTime quitDeadline = DateTime.UtcNow + _closePreviousLimit - _quitAnswerMargin;

		foreach (PipeInstance inventor in PreviousInventors(selection, started, inUse))
		{
			// A start does not hold the gate while it waits, so it can move the session during an earlier close.
			if (bridge.IsConnectedToChoice is false || bridge.InventorProcessId != inUse)
				break;

			outcomes.Add(started.IsHung(inventor.ProcessId) || bridge.IsNotResponding(inventor.ProcessId)
				? StaysOpen(inventor, "inventor-not-responding", "It does not respond.")
				: await CloseOnePreviousAsync(previous, started, inventor, quitDeadline, limit.Token, cancellationToken).ConfigureAwait(false));
		}

		if (outcomes.Count == 0)
			return result;

		json["previousInventors"] = JsonSerializer.SerializeToNode(outcomes, ToolPipeline.ResultSerializerOptions);

		return json;
	}

	/// <summary>
	/// 	Closes one hidden Inventor, unless it has unsaved changes or is in view.
	/// </summary>
	/// <param name="previous">
	/// 	The connection for the close.
	/// </param>
	/// <param name="started">
	/// 	Gets the mark of an Inventor that was told to quit.
	/// </param>
	/// <param name="inventor">
	/// 	The Inventor.
	/// </param>
	/// <param name="quitDeadline">
	/// 	The time in UTC after which the Inventor does not quit. It must come before <paramref name="limit"/>.
	/// </param>
	/// <param name="limit">
	/// 	Ends the wait for the answer and for the end of the process. It also ends with <paramref name="cancellationToken"/>.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the call.
	/// </param>
	/// <returns>
	/// 	What happened, for the result of the tool.
	/// </returns>
	internal static async Task<object> CloseOnePreviousAsync(
		PreviousInventorBridge previous,
		StartedInventors started,
		PipeInstance inventor,
		DateTime quitDeadline,
		CancellationToken limit,
		CancellationToken cancellationToken)
	{
		using Process? process = OpenProcess(inventor.ProcessId);

		try
		{
			JsonElement answer = await previous.RunAsync(inventor, client => RunJsonSnippetAsync(client, QuitUnlessNeededSnippet(quitDeadline), limit), limit).ConfigureAwait(false);
			string? state = answer.TryGetProperty("state", out JsonElement value) ? value.GetString() : null;

			if (state == "unsaved-changes")
			{
				return new
				{
					processId = inventor.ProcessId,
					release = inventor.ReleaseYear,
					status = state,
					dirty = answer.GetProperty("dirty"),
					message = $"The hidden Inventor process {inventor.ProcessId}, which this session used before, stays open, because these documents have unsaved changes. " +
						$"Ask the user to save or discard them. Then call inventor_use_release with version {inventor.ReleaseYear}, processId {inventor.ProcessId} and keepPrevious true, " +
						"do what the user chose, and close it with inventor_stop. Then go back to the Inventor in use with inventor_use_release."
				};
			}

			if (state == "in-view")
				return StaysOpen(inventor, state, "Its window is in view, so the user can close it.");

			if (state == "too-late")
				return StaysOpen(inventor, "not-closed", TooBusyToClose);

			if (state is null)
				return StaysOpen(inventor, "not-closed", "Its unsaved changes could not be read.");
		}
		catch (IOException)
		{
			// Inventor can end before the add-in answers. The wait below tells if it did.
		}
		catch (InventorBridgeException exception) when (exception.Code == BridgeErrorCodes.NotRunning)
		{
			// The bridge tries a lost answer again, and then finds no pipe, because the add-in unloads before the process ends.
		}
		catch (InventorBridgeException exception)
		{
			if (process is { HasExited: false })
				return StaysOpen(inventor, exception.Code, exception.Message);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested is false)
		{
			return StaysOpen(inventor, "not-closed", TooBusyToClose);
		}

		started.MarkClosing(inventor.ProcessId);

		bool ended = process is null || await WaitForExitAsync(process, limit, cancellationToken).ConfigureAwait(false);

		return new
		{
			processId = inventor.ProcessId,
			release = inventor.ReleaseYear,
			status = ended ? "closed" : "still-closing",
			message = ended
				? $"The hidden Inventor process {inventor.ProcessId}, which this session used before, had no unsaved changes, so it was closed."
				: $"The hidden Inventor process {inventor.ProcessId}, which this session used before, is closing, and did not end yet. This is normal. Check it later with inventor_session."
		};
	}

	private static object DescribeWithoutBridge(int processId) => new
	{
		processId,
		status = "no-bridge",
		message = $"The hidden Inventor process {processId}, which this session started before, stays open, because it does not host the MCP bridge. " +
			"It can still be loading. Tell the user. To close it after it loads, call inventor_use_release again for the Inventor in use. " +
			"If it never loads, it ends with this session."
	};

	private static object StaysOpen(PipeInstance inventor, string status, string reason) => new
	{
		processId = inventor.ProcessId,
		release = inventor.ReleaseYear,
		status,
		message = $"The Inventor process {inventor.ProcessId}, which this session started and used before, stays open. {reason} Tell the user."
	};
}
