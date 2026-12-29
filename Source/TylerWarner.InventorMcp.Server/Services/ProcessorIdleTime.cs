using System.ComponentModel;
using System.Diagnostics;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Measures how long a process did no work, to tell a call that hangs from a call that is long.
/// </summary>
/// <remarks>
/// 	See <c>Docs/Architecture.md</c>, "A call that hangs does not wait for all time".
/// </remarks>
/// <param name="timeProvider">
/// 	The clock.
/// </param>
/// <param name="readProcessorTime">
/// 	Reads the processor time of a process, or null when it cannot be read.
/// 	Null asks Windows.
/// 	Only a test passes it.
/// </param>
internal sealed class ProcessorIdleTime(TimeProvider timeProvider, Func<int, TimeSpan?>? readProcessorTime = null)
{
	/// <summary>
	/// 	The shortest time that one sample covers.
	/// </summary>
	public static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(10);

	/// <summary>
	/// 	The share of one processor core that counts as work.
	/// </summary>
	/// <remarks>
	/// 	An Inventor that does nothing uses less.
	/// </remarks>
	public const double WorkShare = 0.05;

	private readonly Func<int, TimeSpan?> _readProcessorTime = readProcessorTime ?? ReadProcessorTime;
	private int? _process;
	private TimeSpan? _used;
	private TimeSpan _idle;
	private long? _sampled;

	/// <summary>
	/// 	True when the last sample could read the process.
	/// </summary>
	public bool CanRead => _used is not null;

	/// <summary>
	/// 	Takes a sample when the last one is old enough.
	/// </summary>
	/// <param name="processId">
	/// 	The process, or null for none. Another process starts the time again.
	/// </param>
	/// <param name="waitsForUser">
	/// 	True while a dialog is open, which starts the time again.
	/// </param>
	/// <returns>
	/// 	The time with no work until now. A process that cannot be read shows no work.
	/// </returns>
	public TimeSpan Observe(int? processId, bool waitsForUser)
	{
		if (_sampled is not long sampled || processId != _process || waitsForUser)
		{
			_idle = TimeSpan.Zero;
			_ = Sample(processId);

			return _idle;
		}

		TimeSpan elapsed = timeProvider.GetElapsedTime(sampled);

		if (elapsed < SampleInterval)
			return _idle;

		TimeSpan? before = _used;
		TimeSpan? after = Sample(processId);

		if (Works(before, after, elapsed))
			_idle = TimeSpan.Zero;
		// A long gap means that the PC slept, and nothing can work then.
		else if (elapsed < SampleInterval * 3)
			_idle += elapsed;

		return _idle;
	}

	/// <summary>
	/// 	Tells if the processor time of a process shows work.
	/// </summary>
	public static bool Works(TimeSpan? before, TimeSpan? after, TimeSpan elapsed) => after - before >= elapsed * WorkShare;

	/// <summary>
	/// 	Reads the processor time of a process.
	/// </summary>
	/// <returns>
	/// 	The time, or null when the process ended or this account cannot read it.
	/// </returns>
	public static TimeSpan? ReadProcessorTime(int processId)
	{
		try
		{
			using Process process = Process.GetProcessById(processId);

			return process.TotalProcessorTime;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			return null;
		}
	}

	private TimeSpan? Sample(int? processId)
	{
		_process = processId;
		_sampled = timeProvider.GetTimestamp();
		_used = processId is int id ? _readProcessorTime(id) : null;

		return _used;
	}
}
