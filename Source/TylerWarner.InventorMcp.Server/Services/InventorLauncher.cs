using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

using TylerWarner.InventorMcp.Contracts;

using Microsoft.Win32.SafeHandles;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Starts Inventor as a normal child process of the server.
/// </summary>
/// <remarks>
/// 	Do not assign a different parent process.
/// 	Security software can treat that as an attack.
/// 	See <c>Docs/Architecture.md</c>, "The server starts Inventor as its child process".
/// </remarks>
internal static class InventorLauncher
{
	private const int ProcessPowerThrottling = 4;
	private const uint PowerThrottlingVersion = 1;
	private const uint PowerThrottlingExecutionSpeed = 1;

	/// <summary>
	/// 	Starts a program.
	/// </summary>
	/// <remarks>
	/// 	The shell start inherits no handle.
	/// 	The server's standard output carries the MCP protocol, and a program that holds it keeps the client's pipe open.
	/// </remarks>
	/// <param name="executablePath">
	/// 	Full path of the program.
	/// </param>
	/// <param name="arguments">
	/// 	The command line after the program, or null for none.
	/// </param>
	/// <returns>
	/// 	The started process.
	/// </returns>
	/// <exception cref="Win32Exception">
	/// 	Windows did not start the program.
	/// </exception>
	public static Process Start(string executablePath, string? arguments = null)
	{
		ProcessStartInfo startInfo = new(executablePath, arguments ?? string.Empty)
		{
			UseShellExecute = true,
			WorkingDirectory = Path.GetDirectoryName(executablePath)
		};

		return Process.Start(startInfo)
			?? throw new Win32Exception($"Windows returned no process for '{executablePath}'.");
	}

	/// <summary>
	/// 	Starts Inventor hidden, and tells its add-in so.
	/// </summary>
	/// <remarks>
	/// 	The variable goes into the server's own environment for the time of the start, because a shell start cannot have
	/// 	its own variables. So the caller must let only one start run at a time.
	/// </remarks>
	/// <param name="executablePath">
	/// 	Full path of the program.
	/// </param>
	/// <param name="arguments">
	/// 	The command line after the program. Only a test passes other arguments.
	/// </param>
	/// <returns>
	/// 	The started process.
	/// </returns>
	/// <exception cref="Win32Exception">
	/// 	Windows did not start the program.
	/// </exception>
	public static Process StartHidden(string executablePath, string arguments = AutomationProcess.HiddenArguments)
	{
		Environment.SetEnvironmentVariable(HiddenStart.Variable, HiddenStart.Value);

		try
		{
			return Start(executablePath, arguments);
		}
		finally
		{
			Environment.SetEnvironmentVariable(HiddenStart.Variable, null);
		}
	}

	/// <summary>
	/// 	Keeps Windows from running the process at its low power level.
	/// </summary>
	/// <remarks>
	/// 	Windows can slow a program that has no window, and a hidden Inventor then loads many times slower.
	/// 	See <c>Docs/Research/Hidden-Inventor.md</c>.
	/// </remarks>
	/// <param name="process">
	/// 	The process that <see cref="Start"/> returned.
	/// </param>
	/// <returns>
	/// 	False when Windows refused, or when the process ended.
	/// 	A process that runs can then be slow.
	/// </returns>
	public static bool DisablePowerThrottling(Process process)
	{
		// The control bit with no state bit means: never throttle the speed.
		PowerThrottlingState state = new() { Version = PowerThrottlingVersion, ControlMask = PowerThrottlingExecutionSpeed };

		try
		{
			return SetProcessInformation(process.SafeHandle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
		}
		catch (InvalidOperationException)
		{
			// The process ended. The wait for the bridge reports that.
			return false;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PowerThrottlingState
	{
		public uint Version;
		public uint ControlMask;
		public uint StateMask;
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetProcessInformation(SafeProcessHandle handle, int informationClass, ref PowerThrottlingState information, int size);
}
