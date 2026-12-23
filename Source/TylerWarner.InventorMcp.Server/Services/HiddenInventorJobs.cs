using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Ends each hidden Inventor that this server started when the server process ends by force.
/// </summary>
/// <remarks>
/// 	Each hidden Inventor is in its own job object with the kill flag on.
/// 	Only this server holds the job handle, and the handle is not inheritable.
/// 	When the server process ends, Windows closes the handle and ends each process of the job.
/// 	A server that <c>dotnet tool exec</c> starts already has a job of the SDK. A server that runs directly has none.
/// 	Never put the server itself in a job.
/// 	See <c>Docs/Architecture.md</c>, "A hidden Inventor ends with the server".
/// </remarks>
/// <param name="logger">
/// 	The log of the server.
/// </param>
internal sealed partial class HiddenInventorJobs(ILogger<HiddenInventorJobs> logger) : IDisposable
{
	private const int JobObjectExtendedLimitInformation = 9;
	private const uint JobObjectLimitKillOnJobClose = 0x2000;

	private readonly ILogger<HiddenInventorJobs> _logger = logger;
	private readonly List<SafeJobHandle> _jobs = [];
	private readonly Lock _gate = new();

	/// <summary>
	/// 	Puts a process in a new job that ends it with the server.
	/// </summary>
	/// <remarks>
	/// 	A process that the new process starts joins the job too.
	/// 	A failure does not stop the start. The process then stays when the server is ended by force.
	/// </remarks>
	/// <param name="process">
	/// 	The hidden Inventor that the server just started.
	/// </param>
	/// <returns>
	/// 	True when the process is in the job.
	/// </returns>
	public bool Add(Process process)
	{
		SafeJobHandle job = CreateJobObject(IntPtr.Zero, null);

		try
		{
			if (job.IsInvalid)
				throw new Win32Exception(Marshal.GetLastPInvokeError());

			SetKillFlag(job, kill: true);

			if (AssignProcessToJobObject(job, process.SafeHandle) is false)
				throw new Win32Exception(Marshal.GetLastPInvokeError());
		}
		catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
		{
			job.Dispose();
			LogAddFailed(SafeProcessId(process), exception);

			return false;
		}

		lock (_gate)
			_jobs.Add(job);

		return true;
	}

	/// <summary>
	/// 	Sets if a hidden Inventor ends when the server is ended by force.
	/// </summary>
	/// <remarks>
	/// 	Turn it off before the window of the Inventor shows, so the user's work stays.
	/// 	Turn it on again after the window hides.
	/// 	The job is found by the process, not by its id, so an Inventor that the started process handed over to is found
	/// 	too.
	/// </remarks>
	/// <param name="processId">
	/// 	The id of the Inventor process.
	/// </param>
	/// <param name="endWithServer">
	/// 	True to end the process with the server.
	/// </param>
	/// <returns>
	/// 	True when a job of this server holds the process and the flag changed.
	/// </returns>
	public bool SetEndWithServer(int processId, bool endWithServer)
	{
		try
		{
			using Process process = Process.GetProcessById(processId);

			lock (_gate)
			{
				foreach (SafeJobHandle job in _jobs)
				{
					if (IsProcessInJob(process.SafeHandle, job, out bool inJob) && inJob)
					{
						SetKillFlag(job, endWithServer);

						return true;
					}
				}
			}
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
		{
			LogChangeFailed(processId, exception);
		}

		return false;
	}

	/// <summary>
	/// 	Turns the kill flag off for the given processes, so they stay when the server exits.
	/// </summary>
	/// <remarks>
	/// 	The normal end of the server calls it after the cleanup.
	/// 	A process that ended, or that no job of this server holds, is skipped.
	/// </remarks>
	/// <param name="processIds">
	/// 	The ids of the Inventor processes that must stay.
	/// </param>
	public void Keep(IEnumerable<int> processIds)
	{
		foreach (int processId in processIds)
		{
			if (IsRunning(processId))
				_ = SetEndWithServer(processId, endWithServer: false);
		}
	}

	/// <summary>
	/// 	Closes the job handles.
	/// </summary>
	/// <remarks>
	/// 	A job that still has its kill flag on ends its processes now.
	/// </remarks>
	public void Dispose()
	{
		lock (_gate)
		{
			foreach (SafeJobHandle job in _jobs)
				job.Dispose();

			_jobs.Clear();
		}
	}

	private static void SetKillFlag(SafeJobHandle job, bool kill)
	{
		ExtendedLimitInformation information = new();
		information.BasicLimitInformation.LimitFlags = kill ? JobObjectLimitKillOnJobClose : 0;

		if (SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref information, (uint)Marshal.SizeOf<ExtendedLimitInformation>()) is false)
			throw new Win32Exception(Marshal.GetLastPInvokeError());
	}

	private static bool IsRunning(int processId)
	{
		try
		{
			using Process process = Process.GetProcessById(processId);

			return true;
		}
		catch (ArgumentException)
		{
			// No process has the id, so there is nothing to keep.
			return false;
		}
	}

	private static int SafeProcessId(Process process)
	{
		try
		{
			return process.Id;
		}
		catch (InvalidOperationException)
		{
			// The process object has no process. The log then shows 0.
			return 0;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BasicLimitInformation
	{
		public long PerProcessUserTimeLimit;
		public long PerJobUserTimeLimit;
		public uint LimitFlags;
		public nuint MinimumWorkingSetSize;
		public nuint MaximumWorkingSetSize;
		public uint ActiveProcessLimit;
		public nuint Affinity;
		public uint PriorityClass;
		public uint SchedulingClass;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct IoCounters
	{
		public ulong ReadOperationCount;
		public ulong WriteOperationCount;
		public ulong OtherOperationCount;
		public ulong ReadTransferCount;
		public ulong WriteTransferCount;
		public ulong OtherTransferCount;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct ExtendedLimitInformation
	{
		public BasicLimitInformation BasicLimitInformation;
		public IoCounters IoInfo;
		public nuint ProcessMemoryLimit;
		public nuint JobMemoryLimit;
		public nuint PeakProcessMemoryUsed;
		public nuint PeakJobMemoryUsed;
	}

	private sealed class SafeJobHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
	{
		protected override bool ReleaseHandle() => CloseHandle(handle);
	}

	[DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	private static extern SafeJobHandle CreateJobObject(IntPtr attributes, string? name);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetInformationJobObject(SafeJobHandle job, int informationClass, ref ExtendedLimitInformation information, uint size);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool AssignProcessToJobObject(SafeJobHandle job, SafeProcessHandle process);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool IsProcessInJob(SafeProcessHandle process, SafeJobHandle job, out bool result);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(IntPtr handle);
}
