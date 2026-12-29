using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Closes the hidden Inventors of this server when it ends, because no user can see them to close them.
/// </summary>
/// <remarks>
/// 	A client that kills the server skips this.
/// 	The job of <see cref="HiddenInventorJobs"/> then ends the hidden Inventor.
/// </remarks>
internal sealed partial class HiddenInventorCleanup(
	BridgeClient bridge,
	ReleaseSelection selection,
	StartedInventors started,
	HiddenInventorJobs jobs,
	ILogger<HiddenInventorCleanup> logger) : IHostedService
{
	/// <summary>
	/// 	The time limit of the cleanup.
	/// </summary>
	/// <remarks>
	/// 	Longer than the end of an Inventor start, which holds the main thread, and shorter than the 30 s that the host
	/// 	gives all its services.
	/// </remarks>
	private static readonly TimeSpan _limit = TimeSpan.FromSeconds(20);

	private readonly ILogger<HiddenInventorCleanup> _logger = logger;

	public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

	public async Task StopAsync(CancellationToken cancellationToken)
	{
		// Before the cleanup, because it closes the connection and can end the process.
		HashSet<int> reached = ReachedInventors();
		bool gotNoAnswer = false;

		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		limit.CancelAfter(_limit);

		try
		{
			await InventorTool.CloseHiddenAsync(bridge, selection, started, limit.Token).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is InventorBridgeException or IOException or OperationCanceledException)
		{
			gotNoAnswer = exception is OperationCanceledException;
			LogCleanupFailed(exception);
		}
		finally
		{
			// An Inventor that the cleanup left open or could not close can hold unsaved work, so it stays.
			// One that still loads holds none, and no user can see it, so its job ends it when the server exits.
			reached.UnionWith(ReachedInventors());

			// No user can see or save a hidden Inventor that hangs, so its job ends it.
			if (gotNoAnswer)
				_ = reached.RemoveWhere(started.IsHung);

			jobs.Keep(reached);
		}
	}

	/// <summary>
	/// 	The Inventors whose add-in opened its pipe, which are the only ones that a tool call can have changed.
	/// </summary>
	private HashSet<int> ReachedInventors()
	{
		// The other two sources name an Inventor whose pipe is gone (ex. the add-in was unloaded).
		HashSet<int> reached = [.. started.Running().Where(started.IsShielded)];
		reached.UnionWith(selection.RunningInstances().Select(static instance => instance.ProcessId));

		if (bridge.InventorProcessId is int connected)
			_ = reached.Add(connected);

		return reached;
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "A hidden Inventor that this server started could not be closed.")]
	private partial void LogCleanupFailed(Exception exception);
}
