using System.Runtime.CompilerServices;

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
/// <param name="bridge">
/// 	Runs the close in the Inventor.
/// </param>
/// <param name="selection">
/// 	Finds the hidden Inventors.
/// </param>
/// <param name="started">
/// 	The Inventors that this server started.
/// </param>
/// <param name="jobs">
/// 	Ends an Inventor with the server.
/// </param>
/// <param name="confirmations">
/// 	Tells which Inventor did not respond to a call of the panel, which ran in another server process.
/// </param>
/// <param name="timeProvider">
/// 	The clock of the check for work.
/// </param>
/// <param name="logger">
/// 	The log of the server.
/// </param>
/// <param name="readProcessorTime">
/// 	Reads the processor time of a process. Null for <see cref="ProcessorIdleTime.ReadProcessorTime(int)"/>.
/// </param>
internal sealed partial class HiddenInventorCleanup(
	BridgeClient bridge,
	ReleaseSelection selection,
	StartedInventors started,
	HiddenInventorJobs jobs,
	PendingConfirmations confirmations,
	TimeProvider timeProvider,
	ILogger<HiddenInventorCleanup> logger,
	Func<int, TimeSpan?>? readProcessorTime = null) : IHostedService
{
	/// <summary>
	/// 	The time limit of the cleanup.
	/// </summary>
	/// <remarks>
	/// 	Longer than the end of an Inventor start, which holds the main thread, and shorter than the 30 s that the host
	/// 	gives all its services.
	/// </remarks>
	private static readonly TimeSpan _limit = TimeSpan.FromSeconds(20);

	/// <summary>
	/// 	The start of the cleanup, whose work does not count.
	/// </summary>
	/// <remarks>
	/// 	The add-in works for a new connection and compiles the snippet of the close, also when the main thread hangs.
	/// </remarks>
	public static readonly TimeSpan OwnWork = TimeSpan.FromSeconds(10);

	private readonly ILogger<HiddenInventorCleanup> _logger = logger;
	private readonly Func<int, TimeSpan?> _readProcessorTime = readProcessorTime ?? ProcessorIdleTime.ReadProcessorTime;

	/// <summary>
	/// 	The pause between two attempts to reach an Inventor that did not respond.
	/// </summary>
	private static readonly TimeSpan _retryInterval = TimeSpan.FromSeconds(1);

	private volatile Dictionary<int, WorkSample>? _samples;

	public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

	public async Task StopAsync(CancellationToken cancellationToken)
	{
		// Before the cleanup, because it closes the connection and can end the process.
		HashSet<int> reached = ReachedInventors();
		bool gotNoAnswer = false;

		// The Inventors that did not answer a call before. Only these can end by force.
		int[] suspects = [.. started.Running().Where(processId => started.IsHung(processId) || bridge.IsNotResponding(processId) || confirmations.DidNotRespond(processId))];
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		limit.CancelAfter(_limit);

		await using ConfiguredAsyncDisposable afterOwnWork = timeProvider
			.CreateTimer(_ => TakeSamples(suspects), null, suspects.Length == 0 ? Timeout.InfiniteTimeSpan : OwnWork, Timeout.InfiniteTimeSpan)
			.ConfigureAwait(false);

		try
		{
			// The bridge sends nothing on the connection of a call that hangs, and Inventor can answer again now.
			if (bridge.NotRespondingProcessId is not null)
				await bridge.CloseAsync().ConfigureAwait(false);

			await CloseHiddenAsync(suspects.Length > 0, limit.Token).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is InventorBridgeException or IOException or OperationCanceledException)
		{
			gotNoAnswer = exception is OperationCanceledException;

			if (gotNoAnswer)
				MarkFromSamples();

			LogCleanupFailed(exception);
		}
		finally
		{
			// An Inventor that the cleanup left open or could not close can hold unsaved work, so it stays.
			// One that still loads holds none, and no user can see it, so its job ends it when the server exits.
			reached.UnionWith(ReachedInventors());

			// No user can see or save a hidden Inventor that hangs, so its job ends it.
			// One that answered the cleanup is no longer in the list of started ones.
			if (gotNoAnswer)
				_ = reached.RemoveWhere(processId => started.IsHung(processId) && started.Contains(processId));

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

	/// <summary>
	/// 	Closes the hidden Inventors, and tries again until the limit when one that did not respond cannot be reached.
	/// </summary>
	/// <remarks>
	/// 	An add-in whose runtime is blocked fails the connection at once. Its Inventor needs the full time to work again.
	/// </remarks>
	private async Task CloseHiddenAsync(bool triesAgain, CancellationToken cancellationToken)
	{
		while (true)
		{
			try
			{
				await InventorTool.CloseHiddenAsync(bridge, selection, started, cancellationToken).ConfigureAwait(false);

				return;
			}
			catch (Exception exception) when (triesAgain && BridgeClient.IsNoAnswer(exception))
			{
				await Task.Delay(_retryInterval, timeProvider, cancellationToken).ConfigureAwait(false);
			}
		}
	}

	private void TakeSamples(int[] processIds) =>
		_samples = processIds.ToDictionary(static processId => processId, processId => new WorkSample(_readProcessorTime(processId), timeProvider.GetTimestamp()));

	/// <summary>
	/// 	Marks each Inventor that did no work since its sample as hung, and takes the mark from one that worked.
	/// </summary>
	/// <remarks>
	/// 	With no sample, or with a process that cannot be read, the mark stays as it is.
	/// </remarks>
	private void MarkFromSamples()
	{
		foreach ((int processId, WorkSample sample) in _samples ?? [])
		{
			if (sample.Used is null || _readProcessorTime(processId) is not { } used)
				continue;

			if (ProcessorIdleTime.Works(sample.Used, used, timeProvider.GetElapsedTime(sample.Taken)))
				started.ClearHung(processId);
			else
				started.MarkHung(processId);
		}
	}

	private sealed record WorkSample(TimeSpan? Used, long Taken);

	[LoggerMessage(Level = LogLevel.Warning, Message = "A hidden Inventor that this server started could not be closed.")]
	private partial void LogCleanupFailed(Exception exception);
}
