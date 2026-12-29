using System.ComponentModel;
using System.Diagnostics;

using TylerWarner.InventorMcp.Server.Bridge;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Protocol;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Ends the server when the client is gone and a tool call never returns.
/// </summary>
/// <remarks>
/// 	The MCP library lets running calls finish after the client closes stdin, and has no time limit.
/// 	A deadlock in Inventor would keep the server, and a hidden Inventor, for all time.
/// 	A call can also be long and correct (ex. a large rebuild), so only a time with no work counts, not the full time.
/// 	See <c>Docs/Architecture.md</c>, "A call that hangs does not keep the server".
/// </remarks>
/// <param name="transport">
/// 	The connection to the client.
/// </param>
/// <param name="bridge">
/// 	Gives the Inventor process that the calls use.
/// </param>
/// <param name="dialogs">
/// 	Finds an open dialog, which waits for the user and is not a hang.
/// </param>
/// <param name="started">
/// 	Gets the mark of the hung process, for <see cref="HiddenInventorCleanup"/>.
/// </param>
/// <param name="lifetime">
/// 	Stops the host, which cancels the running calls.
/// </param>
/// <param name="timeProvider">
/// 	The clock.
/// </param>
/// <param name="logger">
/// 	The log of the server.
/// </param>
/// <param name="readProcessorTime">
/// 	Reads the processor time of a process, or null when it cannot be read.
/// 	Null asks Windows.
/// 	Only a test passes it.
/// </param>
internal sealed partial class HungCallWatch(
	ITransport transport,
	BridgeClient bridge,
	IBlockingDialogs dialogs,
	StartedInventors started,
	IHostApplicationLifetime lifetime,
	TimeProvider timeProvider,
	ILogger<HungCallWatch> logger,
	Func<int, TimeSpan?>? readProcessorTime = null) : BackgroundService
{
	/// <summary>
	/// 	The time with no work after which a call counts as hung.
	/// </summary>
	/// <remarks>
	/// 	Long, because a call can also wait with no processor time (ex. for a network drive).
	/// </remarks>
	public static readonly TimeSpan HungAfter = TimeSpan.FromMinutes(5);

	/// <summary>
	/// 	The time between two checks.
	/// </summary>
	public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(10);

	/// <summary>
	/// 	The processor time in one <see cref="CheckInterval"/> that counts as work.
	/// </summary>
	/// <remarks>
	/// 	5 % of one core. An Inventor that does nothing uses less.
	/// </remarks>
	public static readonly TimeSpan WorkInInterval = TimeSpan.FromMilliseconds(500);

	private readonly ILogger<HungCallWatch> _logger = logger;
	private readonly Func<int, TimeSpan?> _readProcessorTime = readProcessorTime ?? ReadProcessorTime;

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		// The transport can also end with an error, which is an end of the client too.
		await transport.MessageReader.Completion.WaitAsync(stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

		int? process = bridge.InventorProcessId;
		TimeSpan? used = ProcessorTime(process);
		TimeSpan idle = TimeSpan.Zero;

		using PeriodicTimer timer = new(CheckInterval, timeProvider);

		// With no running call, the host stops now, and the token ends this wait.
		while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
		{
			int? processNow = bridge.InventorProcessId;
			TimeSpan? usedNow = ProcessorTime(processNow);

			bool works = processNow != process || usedNow - used >= WorkInInterval;
			bool waitsForUser = processNow is int blocked && dialogs.Detect(blocked).Dialogs.Count > 0;

			(process, used) = (processNow, usedNow);
			idle = works || waitsForUser ? TimeSpan.Zero : idle + CheckInterval;

			if (idle < HungAfter)
				continue;

			if (process is int hung)
				started.MarkHung(hung);

			LogHung(HungAfter.TotalMinutes, process);
			lifetime.StopApplication();

			return;
		}
	}

	private TimeSpan? ProcessorTime(int? processId) => processId is int id ? _readProcessorTime(id) : null;

	private static TimeSpan? ReadProcessorTime(int processId)
	{
		try
		{
			using Process process = Process.GetProcessById(processId);

			return process.TotalProcessorTime;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			// The process ended, or this account cannot read it. It then shows no work.
			return null;
		}
	}
}
