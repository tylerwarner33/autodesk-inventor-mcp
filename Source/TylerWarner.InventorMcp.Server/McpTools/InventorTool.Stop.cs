using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	How long the stop waits for Inventor to end.
	/// </summary>
	/// <remarks>
	/// 	Stays under what clients wait for one call.
	/// </remarks>
	private static readonly TimeSpan _stopWaitLimit = TimeSpan.FromSeconds(30);

	/// <summary>
	/// 	The pause between two questions to an Inventor that does not answer.
	/// </summary>
	private static readonly TimeSpan _askAgainInterval = TimeSpan.FromMilliseconds(500);

	/// <summary>
	/// 	Lists the documents with unsaved changes. A document that was never saved has no file name, so its display name
	/// 	is used.
	/// </summary>
	private const string UnsavedDocumentsSnippet = """
		var dirty = Application.Documents.OfType<Document>()
			.Where(document => document.Dirty)
			.Select(document => string.IsNullOrEmpty(document.FullFileName) ? document.DisplayName : document.FullFileName)
			.ToList();
		return System.Text.Json.JsonSerializer.Serialize(new { dirty, openDocuments = Application.Documents.Count });
		""";

	[McpServerTool(Name = "inventor_stop", Title = "Close an Inventor that this server started", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
	[Description("""
		Closes an Autodesk Inventor process that inventor_start started in this server, the same as a click on the close
		button of its window. Call it only when the user asks to close that Inventor.

		It never closes an Inventor that the user opened, or that another MCP client or an earlier server started. It
		closes only the Inventor that this session uses now. Give the processId from inventor_start or inventor_session.

		It refuses when a document in that Inventor has unsaved changes, and lists them: ask the user to save or close
		them first. Other MCP clients that use the same Inventor lose it, so ask the user first
		when another client can be using it.

		It waits up to 30 s for the process to end. On waiting-for-user, a dialog holds the close: tell the user, and
		never answer it for them.

		Set endNotResponding only after a call returned inventor-not-responding and the user chose to end that Inventor.
		It ends a hidden Inventor by force, and its unsaved changes are lost. The user must confirm each
		such call.

		After the close, this session uses no Inventor until inventor_use_release or inventor_start.
		""")]
	public static async Task<object> StopAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		StartedInventors started,
		IBlockingDialogs dialogs,
		TimeProvider timeProvider,
		PendingConfirmations confirmations,
		[Description("The id of the Inventor process to close, from inventor_start or inventor_session.")] int processId,
		[Description("True to end a hidden Inventor that does not respond, by force. Its unsaved changes are lost.")] bool endNotResponding = false,
		CancellationToken cancellationToken = default)
	{
		if (started.Contains(processId) is false)
		{
			return new
			{
				error = "not-started-here",
				message = $"This server did not start the Inventor process {processId}, or it no longer runs, so this server does not close it. " +
					"Nothing was closed. Ask the user to close that Inventor.",
				startedHere = started.Running()
			};
		}

		// The unsaved changes can be read only through the bridge of this session, so the process must be the one in use.
		int? sessionProcess = selection.ChosenProcessId ?? bridge.InventorProcessId;

		if (sessionProcess != processId)
		{
			return new
			{
				error = "not-this-session",
				message = $"This session uses {(sessionProcess is int used ? $"the Inventor process {used}" : "no Inventor process")}, not {processId}. " +
					$"Nothing was closed. To close {processId}, ask the user, then call inventor_use_release with its release, its processId and keepPrevious true, and call inventor_stop again.",
				startedHere = started.Running()
			};
		}

		return await UnlessBlockedAsync(
			bridge,
			async () =>
			{
				bool hangs = endNotResponding && bridge.NotRespondingProcessId == processId;

				if (endNotResponding && hangs is false && (confirmations.DidNotRespond(processId) || bridge.IsNotResponding(processId)))
					return await EndUnlessItAnswersAsync(bridge, selection, timeProvider, processId, cancellationToken).ConfigureAwait(false);

				if (hangs is false)
				{
					object closed = await CloseIfSavedAsync(bridge, selection, dialogs, processId, cancellationToken).ConfigureAwait(false);

					// The close itself can find that Inventor hangs, and the user already confirmed the end.
					if (endNotResponding is false || bridge.NotRespondingProcessId != processId)
						return closed;
				}

				return await EndNotRespondingAsync(
					() => bridge.NotRespondingProcessId == processId,
					selection,
					timeProvider,
					processId,
					ProcessorIdleTime.ReadProcessorTime,
					cancellationToken).ConfigureAwait(false);
			},
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 	Says if <see cref="EndNotRespondingAsync"/> can end a process: this server started it hidden, and it has no window.
	/// </summary>
	internal static bool CanEndByForce(StartedInventors started, int processId)
	{
		using Process? inventor = OpenProcess(processId);

		return inventor is not null
			&& started.Contains(processId)
			&& AutomationProcess.IsAutomation(processId)
			&& inventor.MainWindowHandle == IntPtr.Zero;
	}

	/// <summary>
	/// 	Ends a hidden process that did not respond to the process of the panel, unless it answers this process.
	/// </summary>
	private static async Task<object> EndUnlessItAnswersAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		TimeProvider timeProvider,
		int processId,
		CancellationToken cancellationToken)
	{
		// A new connection makes the add-in work, so it comes before the check for work.
		try
		{
			_ = await bridge.TryConnectAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (BridgeClient.IsNoAnswer(exception))
		{
			// The add-in can accept the pipe and then not answer the handshake.
		}

		using CancellationTokenSource end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		Task answer = AskUntilItAnswersAsync(bridge, timeProvider, end.Token);

		try
		{
			return await EndNotRespondingAsync(
				() => answer.IsCompletedSuccessfully is false,
				selection,
				timeProvider,
				processId,
				ProcessorIdleTime.ReadProcessorTime,
				cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			await end.CancelAsync().ConfigureAwait(false);
			await answer.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
		}
	}

	/// <summary>
	/// 	Asks Inventor for its state until it answers. It completes with success only after an answer.
	/// </summary>
	/// <remarks>
	/// 	An error of the add-in, or a dialog, is also an answer: Inventor does not hang.
	/// </remarks>
	internal static async Task AskUntilItAnswersAsync(BridgeClient bridge, TimeProvider timeProvider, CancellationToken cancellationToken)
	{
		while (true)
		{
			try
			{
				_ = await bridge.InvokeAsync<Contracts.Models.SessionInfo>(Contracts.BridgeOperations.Session, null, cancellationToken).ConfigureAwait(false);

				return;
			}
			catch (Exception exception) when (BridgeClient.IsNoAnswer(exception))
			{
				await Task.Delay(_askAgainInterval, timeProvider, cancellationToken).ConfigureAwait(false);
			}
			catch (InventorBridgeException)
			{
				return;
			}
		}
	}

	/// <summary>
	/// 	Ends a hidden process that does not respond, by force.
	/// </summary>
	/// <remarks>
	/// 	The user can take a long time to confirm, so the process must show again that it does no work.
	/// </remarks>
	internal static async Task<object> EndNotRespondingAsync(
		Func<bool> isNotResponding,
		ReleaseSelection selection,
		TimeProvider timeProvider,
		int processId,
		Func<int, TimeSpan?> readProcessorTime,
		CancellationToken cancellationToken)
	{
		using Process? inventor = OpenProcess(processId);

		if (inventor is null)
			return Closed(selection, processId);

		if (AutomationProcess.IsAutomation(processId) is false || inventor.MainWindowHandle != IntPtr.Zero)
		{
			return new
			{
				error = "inventor-has-window",
				message = $"The Inventor process {processId} has a window, or was not started hidden, so the server does not end it. Nothing was ended. " +
					"Ask the user to look at the window, and to end that Inventor.exe in Task Manager if it hangs."
			};
		}

		TimeSpan? before = readProcessorTime(processId);
		long began = timeProvider.GetTimestamp();
		await Task.Delay(ProcessorIdleTime.SampleInterval, timeProvider, cancellationToken).ConfigureAwait(false);
		TimeSpan? after = readProcessorTime(processId);

		if (isNotResponding() is false || before is null || after is null || ProcessorIdleTime.Works(before, after, timeProvider.GetElapsedTime(began)))
		{
			return new
			{
				error = "inventor-works-again",
				message = $"The Inventor process {processId} works or answers again, so it was not ended. Read its state with inventor_session."
			};
		}

		inventor.Kill();

		return await WaitForExitAsync(inventor, _stopWaitLimit, cancellationToken).ConfigureAwait(false)
			? new
			{
				status = "ended",
				processId,
				message = $"The Inventor process {processId} did not respond and was ended by force. Its unsaved changes are lost. Tell the user. " +
					"This session uses no Inventor now. When the user wants to continue, call inventor_start.",
				runningInstances = Instances(selection)
			}
			: new
			{
				status = "still-closing",
				processId,
				message = $"Windows did not end the Inventor process {processId} within {_stopWaitLimit.TotalSeconds:0} s. Tell the user."
			};
	}

	/// <summary>
	/// 	Closes the process when no document has unsaved changes, and waits for it to end.
	/// </summary>
	private static async Task<object> CloseIfSavedAsync(BridgeClient bridge, ReleaseSelection selection, IBlockingDialogs dialogs, int processId, CancellationToken cancellationToken)
	{
		JsonElement documents;

		try
		{
			documents = await RunJsonSnippetAsync(bridge, UnsavedDocumentsSnippet, cancellationToken).ConfigureAwait(false);
		}
		catch (InventorBridgeException exception)
		{
			return new
			{
				error = exception.Code,
				message = $"The unsaved changes in the Inventor process {processId} could not be read, so nothing was closed. {exception.Message}"
			};
		}

		// The snippet must have run in the process that is closed, not in another one.
		if (bridge.InventorProcessId != processId || documents.TryGetProperty("dirty", out JsonElement dirtyList) is false)
		{
			return new
			{
				error = "unsaved-changes-unknown",
				message = $"The unsaved changes in the Inventor process {processId} could not be read, so nothing was closed. Tell the user.",
				detail = documents
			};
		}

		string[] dirty = [.. dirtyList.EnumerateArray().Select(static name => name.GetString() ?? string.Empty)];

		if (dirty.Length > 0)
		{
			return new
			{
				error = "unsaved-changes",
				message = $"These documents in the Inventor process {processId} have unsaved changes, so nothing was closed. " +
					"Ask the user to save or close them, then call inventor_stop again.",
				dirty
			};
		}

		using Process? inventor = OpenProcess(processId);

		if (inventor is null)
			return Closed(selection, processId);

		// An Inventor that was started hidden ignores the close message, and the close button only hides its window.
		if (AutomationProcess.IsAutomation(processId))
		{
			await QuitAsync(bridge, cancellationToken).ConfigureAwait(false);
		}
		// The same message as a click on the close button: Inventor runs its own shutdown, and the add-in closes its pipe.
		else if (inventor.CloseMainWindow() is false)
		{
			return new
			{
				error = "no-main-window",
				message = $"The Inventor process {processId} has no main window that takes a close request now (ex. a window " +
					"that a dialog disables). Nothing was closed. Tell the user."
			};
		}

		if (await WaitForExitAsync(inventor, _stopWaitLimit, cancellationToken).ConfigureAwait(false))
			return Closed(selection, processId);

		// A dialog can hold the close (ex. a question from an add-in). It needs a person.
		BlockState state = await Task.Run(() => dialogs.Detect(processId), cancellationToken).ConfigureAwait(false);

		if (state is { Blocked: true, Dialogs.Count: > 0 })
		{
			return new
			{
				status = "waiting-for-user",
				processId,
				message = $"The Inventor process {processId} got the close request, but a dialog waits for the user. Tell the user, and never " +
					"answer the dialog for them. Do not call inventor_stop again.",
				blockedByDialog = state.Summary,
				dialogs = state.Dialogs.Select(dialog => DescribeDialog(dialog, bridge.DialogSettings))
			};
		}

		return new
		{
			status = "still-closing",
			processId,
			message = $"The Inventor process {processId} got the close request, but it did not end within {_stopWaitLimit.TotalSeconds:0} s. " +
				"Check later with inventor_session. Do not call inventor_stop again."
		};
	}

	private static object Closed(ReleaseSelection selection, int processId) => new
	{
		status = "closed",
		processId,
		message = $"The Inventor process {processId} closed. This session uses no Inventor now. To use another one, ask the user, " +
			"then call inventor_use_release, or inventor_start when the user asks for a new Inventor.",
		runningInstances = Instances(selection)
	};

	private static Process? OpenProcess(int processId)
	{
		try
		{
			return Process.GetProcessById(processId);
		}
		catch (ArgumentException)
		{
			// No process has the id.
			return null;
		}
	}

	/// <summary>
	/// 	Waits for a process to end.
	/// </summary>
	/// <returns>
	/// 	True when the process ended within the wait.
	/// </returns>
	private static async Task<bool> WaitForExitAsync(Process process, TimeSpan wait, CancellationToken cancellationToken)
	{
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		limit.CancelAfter(wait);

		return await WaitForExitAsync(process, limit.Token, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 	Waits for a process to end, until the limit.
	/// </summary>
	/// <returns>
	/// 	True when the process ended before the limit.
	/// </returns>
	private static async Task<bool> WaitForExitAsync(Process process, CancellationToken limit, CancellationToken cancellationToken)
	{
		try
		{
			await process.WaitForExitAsync(limit).ConfigureAwait(false);

			return true;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested is false)
		{
			return false;
		}
	}
}
