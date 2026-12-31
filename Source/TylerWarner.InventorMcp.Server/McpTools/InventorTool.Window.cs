using System.ComponentModel;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	Stops COM from giving this Inventor to another program that asks for <c>Inventor.Application</c>, and loads
	/// 	two network DLLs of .NET before the first document.
	/// </summary>
	/// <remarks>
	/// 	Inventor registers itself with COM when it starts with the automation switch. A program that creates an Inventor
	/// 	would then get this one, open documents in it, and quit it.
	/// 	A background thread that loads one of these DLLs during the first document can deadlock Inventor 2027.
	/// 	The module constructor makes .NET finish the load on the main thread, while no feature DLL loads.
	/// 	See <c>.agents/rules/hidden-inventor.md</c>.
	/// </remarks>
	private const string ShieldSnippet = """
		[System.Runtime.InteropServices.DllImport("ole32.dll")] static extern int CoSuspendClassObjects();
		try
		{
			foreach (string name in new[] { "System.Net.Quic", "System.Net.NetworkInformation" })
				System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(System.Reflection.Assembly.Load(name).ManifestModule.ModuleHandle);
		}
		catch (Exception)
		{
			// The load only prevents a rare hang, so a failure must not stop the start.
		}

		return System.Text.Json.JsonSerializer.Serialize(new
		{
			result = CoSuspendClassObjects(),
			start = System.Environment.GetEnvironmentVariable("INVENTORMCP_HIDDEN_START")
		});
		""";

	private const string UnsavedCheckSnippet = """
		var inventor = Application;
		Func<bool> unsaved = () => inventor.Documents.OfType<Document>().Any(document => document.Dirty);

		""";

	/// <summary>
	/// 	Quits an Inventor that was started hidden after the user closes its window.
	/// </summary>
	/// <remarks>
	/// 	The close button of such an Inventor only hides its window. With the server gone, nothing could show or close it
	/// 	again. So a timer on the main thread stays in Inventor, and quits it after the window hides.
	/// 	The timer type comes by name, because a snippet has no reference to Windows Forms, which Inventor loads.
	/// 	A tick must not throw, because Inventor would get the exception. Inventor can refuse a call while it is busy, and
	/// 	the next tick tries again.
	/// </remarks>
	private const string QuitAfterHideSnippet = """

		dynamic watch = Activator.CreateInstance(Type.GetType("System.Windows.Forms.Timer, System.Windows.Forms", throwOnError: true));
		watch.Interval = 1000;
		watch.Tick += new EventHandler((sender, arguments) =>
		{
			try
			{
				if (inventor.Visible) return;
				if (unsaved()) { inventor.Visible = true; return; }
				watch.Stop();
				inventor.Quit();
			}
			catch (Exception)
			{
				watch.Start();
			}
		});
		watch.Start();
		return "{}";
		""";

	/// <summary>
	/// 	Closes an Inventor that was started hidden, or leaves it to the user when it has unsaved changes or is in view with
	/// 	a document open.
	/// </summary>
	internal const string LeaveOrQuitSnippet = UnsavedCheckSnippet + """
		bool keep = unsaved();
		if (keep) inventor.Visible = true;
		else keep = inventor.Visible && inventor.Documents.Count > 0;

		if (keep is false)
		{
			inventor.Quit();
			return "{}";
		}

		""" + QuitAfterHideSnippet;

	/// <summary>
	/// 	Shows an Inventor that was started hidden and that a dialog blocks, and leaves it to the user.
	/// </summary>
	/// <remarks>
	/// 	It runs inside the modal loop of the dialog, so it must not quit Inventor or change a document.
	/// </remarks>
	internal const string ShowAndLeaveSnippet = UnsavedCheckSnippet + """
		inventor.Visible = true;

		""" + QuitAfterHideSnippet;

	private const string QuitSnippet = """
		Application.Quit();
		return "{}";
		""";

	[McpServerTool(Name = "inventor_window", Title = "Show or hide the Inventor window", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
	[Description("""
		Shows or hides the window of the Inventor that this session uses. Use it to show an Inventor that inventor_start
		started with hidden, ex. when the user wants to see the model, and to hide it again.

		It hides only an Inventor that this server started hidden, never one that the user opened.

		The close button of an Inventor that was started hidden only hides the window. To close that Inventor, use
		inventor_stop.
		""")]
	public static async Task<object> WindowAsync(
		BridgeClient bridge,
		StartedInventors started,
		HiddenInventorJobs jobs,
		[Description("True to show the window, false to hide it.")] bool visible,
		CancellationToken cancellationToken = default) =>
		await UnlessBlockedAsync(
			bridge,
			() => SafeAsync(async () =>
			{
				// Connects first, so the process of the check is the process of the change.
				_ = await bridge.InvokeAsync<Contracts.Models.SessionInfo>(Contracts.BridgeOperations.Session, null, cancellationToken).ConfigureAwait(false);

				if (visible is false && (bridge.InventorProcessId is not int processId || IsHiddenStart(started, processId) is false))
				{
					return new
					{
						error = "not-started-hidden",
						message = $"This server did not start the Inventor process {bridge.InventorProcessId} hidden, so it does not hide its window. Nothing changed."
					};
				}

				// A window that the user can see holds work, so that Inventor no longer ends with the server.
				if (visible && bridge.InventorProcessId is int shownId)
					_ = jobs.SetEndWithServer(shownId, endWithServer: false);

				JsonElement window = await RunJsonSnippetAsync(
					bridge,
					$$"""
					Application.Visible = {{(visible ? "true" : "false")}};
					return System.Text.Json.JsonSerializer.Serialize(new { visible = Application.Visible });
					""",
					cancellationToken).ConfigureAwait(false);

				if (visible is false && bridge.InventorProcessId is int hiddenId)
					_ = jobs.SetEndWithServer(hiddenId, endWithServer: true);

				return (object)new { processId = bridge.InventorProcessId, window };
			}),
			cancellationToken).ConfigureAwait(false);

	private static bool IsHiddenStart(StartedInventors started, int processId) =>
		started.Contains(processId) && AutomationProcess.IsAutomation(processId);

	/// <summary>
	/// 	Finds a hidden Inventor that this server started and that hosts the bridge.
	/// </summary>
	/// <remarks>
	/// 	A start skips an Inventor that was told to quit. The cleanup at the end of the server does not, because a dialog can
	/// 	hold that quit.
	/// </remarks>
	private static PipeInstance? FindHidden(ReleaseSelection selection, StartedInventors started, int? releaseYear, int? onlyProcess = null, bool skipClosing = false) =>
		selection.RunningInstances().FirstOrDefault(instance =>
			instance.IsAutomation
			&& (onlyProcess is null || instance.ProcessId == onlyProcess)
			&& started.Contains(instance.ProcessId)
			&& (skipClosing is false || started.IsClosing(instance.ProcessId) is false)
			&& (releaseYear is null || instance.ReleaseYear == releaseYear));

	/// <summary>
	/// 	Runs <see cref="ShieldSnippet"/> one time in a hidden Inventor that this server started, and in no other.
	/// </summary>
	/// <remarks>
	/// 	The add-in does this itself before its first work (<see cref="Contracts.HiddenStart"/>). The snippet stays for an older add-in.
	/// 	A failure (ex. a dialog at the start) does not fail the call. The next inventor_session tries again.
	/// 	The add-in reports when another program got the process before the shield. That program works in it and can close
	/// 	it, so the server gives it up: it does not use it, and does not close it.
	/// </remarks>
	/// <returns>
	/// 	The result to return when another program got the process, else null.
	/// </returns>
	private static async Task<object?> ShieldHiddenAsync(BridgeClient bridge, ReleaseSelection selection, StartedInventors started, HiddenInventorJobs jobs, CancellationToken cancellationToken)
	{
		if (bridge.InventorProcessId is not int processId || IsHiddenStart(started, processId) is false || started.IsShielded(processId))
			return null;

		// Read before the wait, because another call can move the session while the snippet runs.
		int? year = selection.Chosen;

		try
		{
			JsonElement shielded = await RunJsonSnippetAsync(bridge, ShieldSnippet, cancellationToken).ConfigureAwait(false);

			if (shielded.TryGetProperty("result", out JsonElement result) && result.GetInt32() == 0)
				started.MarkShielded(processId);

			return IsTaken(shielded) ? GiveUpTaken(selection, started, jobs, processId, year) : null;
		}
		catch (InventorBridgeException)
		{
			// The caller reports the state of Inventor.
			return null;
		}
	}

	/// <summary>
	/// 	Reads the answer of <see cref="ShieldSnippet"/>.
	/// </summary>
	internal static bool IsTaken(JsonElement shielded) =>
		shielded.TryGetProperty("start", out JsonElement start)
		&& start.ValueKind is JsonValueKind.String
		&& start.ValueEquals(Contracts.HiddenStart.Taken);

	/// <summary>
	/// 	Forgets a hidden Inventor that another program got through COM.
	/// </summary>
	/// <remarks>
	/// 	A choice that another call made meanwhile stays.
	/// </remarks>
	internal static object GiveUpTaken(ReleaseSelection selection, StartedInventors started, HiddenInventorJobs jobs, int processId, int? year = null)
	{
		year ??= selection.Chosen;
		started.Remove(processId);

		if (selection.ChosenProcessId == processId)
			selection.Choose(null);

		// The other program works in it, so it must not end with this server.
		_ = jobs.SetEndWithServer(processId, endWithServer: false);

		return new
		{
			error = "inventor-taken",
			processId,
			message = $"Another program asked Windows for Inventor at the same moment, and got the hidden Inventor process {processId}. It can close it at any time, " +
				"so this session does not use it, and leaves it to that program. Do not close it. " +
				$"Call inventor_start again now with version {year} and hidden set to true. You do not have to ask the user. " +
				"If this result comes back a second time, stop and tell the user."
		};
	}

	/// <summary>
	/// 	Quits the Inventor of this session through its API.
	/// </summary>
	/// <remarks>
	/// 	The process can end before the add-in answers. The caller waits for the process, so a lost answer is no failure.
	/// </remarks>
	private static async Task QuitAsync(BridgeClient bridge, CancellationToken cancellationToken)
	{
		try
		{
			_ = await RunJsonSnippetAsync(bridge, QuitSnippet, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is InventorBridgeException or IOException)
		{
			// See the remarks.
		}
	}

	/// <summary>
	/// 	Closes the hidden Inventors that this server started, when the server ends.
	/// </summary>
	/// <remarks>
	/// 	In one snippet, so no document can change between the check and the quit. An Inventor with unsaved changes shows
	/// 	its window, so the user can find the work. An Inventor that the user has in view with a document open stays.
	/// 	See <see cref="LeaveOrQuitAsync"/>.
	/// </remarks>
	internal static async Task CloseHiddenAsync(BridgeClient bridge, ReleaseSelection selection, StartedInventors started, CancellationToken cancellationToken)
	{
		while (FindHidden(selection, started, releaseYear: null) is { } hidden)
		{
			selection.ChooseProcess(hidden.ReleaseYear, hidden.ProcessId);

			await LeaveOrQuitAsync(bridge, cancellationToken).ConfigureAwait(false);

			// Only after the answer, so the caller can try again.
			started.Remove(hidden.ProcessId);
		}
	}

	/// <summary>
	/// 	Runs <see cref="LeaveOrQuitSnippet"/>, or <see cref="ShowAndLeaveSnippet"/> when a dialog blocks Inventor.
	/// </summary>
	/// <remarks>
	/// 	Without the second one, the process stays with no window after the user closes the dialog, and nobody can find the
	/// 	work in it.
	/// </remarks>
	internal static async Task LeaveOrQuitAsync(BridgeClient bridge, CancellationToken cancellationToken)
	{
		try
		{
			_ = await RunJsonSnippetAsync(bridge, LeaveOrQuitSnippet, cancellationToken).ConfigureAwait(false);
		}
		catch (InventorBridgeException exception) when (exception.Code == Contracts.BridgeErrorCodes.BlockedByDialog)
		{
			Contracts.Models.ExecutionResult shown = await bridge.InvokeDuringDialogAsync<Contracts.Models.ExecutionResult>(
				Contracts.BridgeOperations.EvalCSharp,
				new Contracts.ExecuteRequest(ScriptPrelude.Apply(ShowAndLeaveSnippet), AllowUnsavedChanges: true, ClientName: bridge.ClientName),
				cancellationToken).ConfigureAwait(false);

			if (shown.Succeeded is false)
				throw new InventorBridgeException(Contracts.BridgeErrorCodes.ExecutionFailed, $"The window of the hidden Inventor could not be shown. {shown.ExceptionMessage}");
		}
	}
}
