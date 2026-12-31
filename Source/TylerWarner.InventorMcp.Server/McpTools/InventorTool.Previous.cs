using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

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
		"Default false: it closes, unless a document in it has unsaved changes.";

	/// <summary>
	/// 	The longest time for the answer of one Inventor, and then for its end.
	/// </summary>
	/// <remarks>
	/// 	An Inventor that hangs must not hold the result of the switch.
	/// </remarks>
	private static readonly TimeSpan _closePreviousLimit = TimeSpan.FromSeconds(15);

	/// <summary>
	/// 	Quits an Inventor that no user can see and that has no unsaved changes.
	/// </summary>
	/// <remarks>
	/// 	In one snippet, so no document can change between the check and the quit.
	/// </remarks>
	internal const string QuitUnlessNeededSnippet = """
		var dirty = Application.Documents.OfType<Document>()
			.Where(document => document.Dirty)
			.Select(document => string.IsNullOrEmpty(document.FullFileName) ? document.DisplayName : document.FullFileName)
			.ToList();
		string state = dirty.Count > 0 ? "unsaved-changes" : Application.Visible ? "in-view" : "closed";
		if (state == "closed") Application.Quit();
		return System.Text.Json.JsonSerializer.Serialize(new { state, dirty });
		""";

	/// <summary>
	/// 	Finds the hidden Inventors that this server started, that the session does not use, and that no call asked to keep.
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
			&& started.Contains(instance.ProcessId)
			&& started.IsKept(instance.ProcessId) is false)];

	/// <summary>
	/// 	Closes the hidden Inventors that the session left, and adds what happened to the result of the tool.
	/// </summary>
	/// <remarks>
	/// 	It runs after the switch. A switch that failed, or an Inventor that still loads, closes nothing, so the session
	/// 	never ends with no Inventor.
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
	/// 	True to keep each Inventor that this server started and that runs now, also after a later switch.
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
		if (keepPrevious)
		{
			foreach (int processId in started.Running())
				started.Keep(processId);

			return result;
		}

		if (result is CallToolResult || bridge.IsConnected is false || bridge.InventorProcessId is not int inUse)
			return result;

		// A failed switch can leave the old connection open. The session then still uses that Inventor.
		if (selection.ChosenProcessId is int chosen && chosen != inUse)
			return result;

		List<object> outcomes = [];

		foreach (PipeInstance inventor in PreviousInventors(selection, started, inUse))
		{
			outcomes.Add(started.IsHung(inventor.ProcessId) || bridge.IsNotResponding(inventor.ProcessId)
				? StaysOpen(inventor, "inventor-not-responding", "It does not respond.")
				: await CloseOnePreviousAsync(previous, inventor, cancellationToken).ConfigureAwait(false));
		}

		if (outcomes.Count == 0 || JsonSerializer.SerializeToNode(result, ToolPipeline.ResultSerializerOptions) is not JsonObject json)
			return result;

		json["previousInventors"] = JsonSerializer.SerializeToNode(outcomes, ToolPipeline.ResultSerializerOptions);

		return json;
	}

	internal static async Task<object> CloseOnePreviousAsync(PreviousInventorBridge previous, PipeInstance inventor, CancellationToken cancellationToken)
	{
		using Process? process = OpenProcess(inventor.ProcessId);
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		limit.CancelAfter(_closePreviousLimit);

		try
		{
			JsonElement answer = await previous.RunAsync(inventor, client => RunJsonSnippetAsync(client, QuitUnlessNeededSnippet, limit.Token), limit.Token).ConfigureAwait(false);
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

			if (state is null)
				return StaysOpen(inventor, "not-closed", "Its unsaved changes could not be read.");
		}
		catch (IOException)
		{
			// Inventor can end before the add-in answers. The wait below tells if it did.
		}
		catch (InventorBridgeException exception)
		{
			if (process is { HasExited: false })
				return StaysOpen(inventor, exception.Code, exception.Message);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested is false)
		{
			return StaysOpen(inventor, "not-closed", $"It did not answer within {_closePreviousLimit.TotalSeconds:0} s.");
		}

		bool ended = process is null || await WaitForExitAsync(process, _closePreviousLimit, cancellationToken).ConfigureAwait(false);

		return new
		{
			processId = inventor.ProcessId,
			release = inventor.ReleaseYear,
			status = ended ? "closed" : "still-closing",
			message = ended
				? $"The hidden Inventor process {inventor.ProcessId}, which this session used before, had no unsaved changes, so it was closed."
				: $"The hidden Inventor process {inventor.ProcessId}, which this session used before, was told to close, and did not end within {_closePreviousLimit.TotalSeconds:0} s. Check it later with inventor_session."
		};
	}

	private static object StaysOpen(PipeInstance inventor, string status, string reason) => new
	{
		processId = inventor.ProcessId,
		release = inventor.ReleaseYear,
		status,
		message = $"The Inventor process {inventor.ProcessId}, which this session started and used before, stays open. {reason} Tell the user."
	};
}
