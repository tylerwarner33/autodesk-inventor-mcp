using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Tells if an Inventor process was started through COM by a program, ex. a build queue.
/// </summary>
/// <remarks>
/// 	COM starts a local server with <c>-Embedding</c> (or <c>/Embedding</c>) on its command line, and a program that starts
/// 	<c>Inventor.exe</c> the way COM does passes the same switch. An Inventor that a user or <c>inventor_start</c> starts has
/// 	no such switch. The program owns that Inventor: it opens and closes documents, and quits it at the end. So a session
/// 	does not choose it unasked. See <c>Docs/Architecture.md</c>, "A process started through COM belongs to its program".
/// </remarks>
internal static class AutomationProcess
{
	private const uint ProcessQueryLimitedInformation = 0x1000;

	private const int ProcessCommandLineInformation = 60;

	/// <summary>
	/// 	Reads the command line of a process and tells if it has the COM <c>Embedding</c> switch.
	/// </summary>
	/// <param name="processId">
	/// 	The id of the process.
	/// </param>
	/// <returns>
	/// 	True when the command line has the switch. False when it has not, or when Windows refuses to tell.
	/// </returns>
	public static bool IsAutomation(int processId) =>
		ReadCommandLine(processId) is string commandLine && HasEmbeddingSwitch(commandLine);

	/// <summary>
	/// 	Tells if a command line has the COM <c>Embedding</c> switch as its own argument.
	/// </summary>
	/// <param name="commandLine">
	/// 	The command line of a process.
	/// </param>
	/// <returns>
	/// 	True for <c>-Embedding</c> or <c>/Embedding</c>, in any case.
	/// </returns>
	public static bool HasEmbeddingSwitch(string commandLine) =>
		commandLine
			.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
			.Any(static argument => argument.Length > 1
				&& argument[0] is '-' or '/'
				&& argument.AsSpan(1).Equals("Embedding", StringComparison.OrdinalIgnoreCase));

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
