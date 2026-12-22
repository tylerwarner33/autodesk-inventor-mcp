using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Tells if an Inventor process was started for automation: through COM by a program (ex. a build queue), or hidden by
/// 	<c>inventor_start</c>.
/// </summary>
/// <remarks>
/// 	COM starts a local server with <c>-Embedding</c> (or <c>/Embedding</c>) on its command line, and a program that starts
/// 	<c>Inventor.exe</c> the way COM does passes the same switch. A hidden start of this server passes only
/// 	<see cref="HiddenArguments"/>. An Inventor that a user starts has no such switch. The program or the session that
/// 	started it owns that Inventor, so another session does not choose it unasked. See <c>Docs/Architecture.md</c>, "A process started through COM belongs to its program".
/// </remarks>
internal static class AutomationProcess
{
	/// <summary>
	/// 	The command line that starts Inventor with no window.
	/// </summary>
	/// <remarks>
	/// 	Inventor ignores a hidden window request in the startup info. See <c>Docs/Research/Hidden-Inventor.md</c>.
	/// </remarks>
	public const string HiddenArguments = "/Automation";

	private const uint ProcessQueryLimitedInformation = 0x1000;

	private const int ProcessCommandLineInformation = 60;

	/// <summary>
	/// 	Reads the command line of a process and tells if it has an automation switch.
	/// </summary>
	/// <param name="processId">
	/// 	The id of the process.
	/// </param>
	/// <returns>
	/// 	True when the command line has the switch. False when it has not, or when Windows refuses to tell.
	/// </returns>
	public static bool IsAutomation(int processId) =>
		ReadCommandLine(processId) is string commandLine && HasAutomationSwitch(commandLine);

	/// <summary>
	/// 	Tells if a command line has the <c>Embedding</c> or the <c>Automation</c> switch as its own argument.
	/// </summary>
	/// <param name="commandLine">
	/// 	The command line of a process.
	/// </param>
	/// <returns>
	/// 	True for <c>-</c> or <c>/</c> with one of the two names, in any case.
	/// </returns>
	public static bool HasAutomationSwitch(string commandLine) =>
		commandLine
			.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
			.Any(static argument => argument.Length > 1
				&& argument[0] is '-' or '/'
				&& (argument.AsSpan(1).Equals("Embedding", StringComparison.OrdinalIgnoreCase)
					|| argument.AsSpan(1).Equals("Automation", StringComparison.OrdinalIgnoreCase)));

	/// <summary>
	/// 	Reads the command line of a process.
	/// </summary>
	/// <remarks>
	/// 	<c>NtQueryInformationProcess</c> with <c>ProcessCommandLineInformation</c> needs only
	/// 	<c>PROCESS_QUERY_LIMITED_INFORMATION</c>, so it also reads a process of the same user that runs elevated.
	/// 	The result is a <c>UNICODE_STRING</c> whose buffer follows it in the same block.
	/// </remarks>
	/// <param name="processId">
	/// 	The id of the process.
	/// </param>
	/// <returns>
	/// 	The command line, or null when Windows refuses to tell.
	/// </returns>
	private static string? ReadCommandLine(int processId)
	{
		using SafeProcessHandle process = OpenProcess(ProcessQueryLimitedInformation, inheritHandle: false, (uint)processId);

		if (process.IsInvalid)
			return null;

		int status = NtQueryInformationProcess(process, ProcessCommandLineInformation, IntPtr.Zero, 0, out int length);

		if (length <= 0)
			return status == 0 ? string.Empty : null;

		IntPtr buffer = Marshal.AllocHGlobal(length);

		try
		{
			if (NtQueryInformationProcess(process, ProcessCommandLineInformation, buffer, length, out _) != 0)
				return null;

			UnicodeString text = Marshal.PtrToStructure<UnicodeString>(buffer);

			return text.Buffer == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(text.Buffer, text.Length / sizeof(char));
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private readonly struct UnicodeString
	{
		public readonly ushort Length;
		public readonly ushort MaximumLength;
		public readonly IntPtr Buffer;
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

	[DllImport("ntdll.dll")]
	private static extern int NtQueryInformationProcess(SafeProcessHandle process, int informationClass, IntPtr information, int informationLength, out int returnLength);
}
