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

	private WorkSample? _sample;

	public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

	public async Task StopAsync(CancellationToken cancellationToken)
	{
		// Before the cleanup, because it closes the connection and can end the process.
		HashSet<int> reached = ReachedInventors();
		bool gotNoAnswer = false;

		// A call that did not get an answer before.
		int? notResponding = bridge.NotRespondingProcessId;
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		limit.CancelAfter(_limit);

		await using ConfiguredAsyncDisposable afterOwnWork = timeProvider
			.CreateTimer(_ => TakeSample(notResponding), null, notResponding is null ? Timeout.InfiniteTimeSpan : OwnWork, Timeout.InfiniteTimeSpan)
			.ConfigureAwait(false);

		try
		{
			// The bridge sends nothing on the connection of a call that hangs, and Inventor can answer again now.
			if (notResponding is not null)
				await bridge.CloseAsync().ConfigureAwait(false);

			await InventorTool.CloseHiddenAsync(bridge, selection, started, limit.Token).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is InventorBridgeException or IOException or OperationCanceledException)
		{
			gotNoAnswer = exception is OperationCanceledException;

			if (gotNoAnswer
				&& notResponding is int hung
				&& Volatile.Read(ref _sample) is { } sample
				&& ProcessorIdleTime.Works(sample.Used, _readProcessorTime(hung), timeProvider.GetElapsedTime(sample.Taken)) is false)
			{
				started.MarkHung(hung);
			}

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

	private void TakeSample(int? processId)
	{
		if (processId is int id)
			Volatile.Write(ref _sample, new WorkSample(_readProcessorTime(id), timeProvider.GetTimestamp()));
	}

	private sealed record WorkSample(TimeSpan? Used, long Taken);

	[LoggerMessage(Level = LogLevel.Warning, Message = "A hidden Inventor that this server started could not be closed.")]
	private partial void LogCleanupFailed(Exception exception);
}
