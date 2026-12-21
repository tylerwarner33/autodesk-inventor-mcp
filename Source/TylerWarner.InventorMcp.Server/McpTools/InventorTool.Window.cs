using System.ComponentModel;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	Stops COM from giving this Inventor to another program that asks for <c>Inventor.Application</c>.
	/// </summary>
	/// <remarks>
	/// 	Inventor registers itself with COM when it starts with the automation switch. A program that creates an Inventor
	/// 	would then get this one, open documents in it, and quit it. See <c>Docs/Research/Hidden-Inventor.md</c>.
	/// </remarks>
	private const string ShieldSnippet = """
		[System.Runtime.InteropServices.DllImport("ole32.dll")] static extern int CoSuspendClassObjects();
		return System.Text.Json.JsonSerializer.Serialize(new { result = CoSuspendClassObjects() });
		""";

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
	private static PipeInstance? FindHidden(ReleaseSelection selection, StartedInventors started, int? releaseYear) =>
		selection.RunningInstances().FirstOrDefault(instance =>
			instance.IsAutomation
			&& started.Contains(instance.ProcessId)
			&& (releaseYear is null || instance.ReleaseYear == releaseYear));

	/// <summary>
	/// 	Runs <see cref="ShieldSnippet"/> one time in a hidden Inventor that this server started, and in no other.
	/// </summary>
	/// <remarks>
	/// 	A failure (ex. a dialog at the start) does not fail the call. The next inventor_session tries again.
	/// </remarks>
	private static async Task ShieldHiddenAsync(BridgeClient bridge, StartedInventors started, CancellationToken cancellationToken)
	{
		if (bridge.InventorProcessId is not int processId || IsHiddenStart(started, processId) is false || started.IsShielded(processId))
			return;

		try
		{
			JsonElement shielded = await RunJsonSnippetAsync(bridge, ShieldSnippet, cancellationToken).ConfigureAwait(false);

			if (shielded.TryGetProperty("result", out JsonElement result) && result.GetInt32() == 0)
				started.MarkShielded(processId);
		}
		catch (InventorBridgeException)
		{
			// The caller reports the state of Inventor.
		}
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
	/// </remarks>
	internal static async Task CloseHiddenAsync(BridgeClient bridge, ReleaseSelection selection, StartedInventors started, CancellationToken cancellationToken)
	{
		while (FindHidden(selection, started, releaseYear: null) is { } hidden)
		{
			started.Remove(hidden.ProcessId);
			selection.ChooseProcess(hidden.ReleaseYear, hidden.ProcessId);

			_ = await RunJsonSnippetAsync(
				bridge,
				"""
				bool unsaved = Application.Documents.OfType<Document>().Any(document => document.Dirty);
				if (unsaved) Application.Visible = true;
				else if (Application.Visible is false || Application.Documents.Count == 0) Application.Quit();
				return "{}";
				""",
				cancellationToken).ConfigureAwait(false);
		}
	}
}
