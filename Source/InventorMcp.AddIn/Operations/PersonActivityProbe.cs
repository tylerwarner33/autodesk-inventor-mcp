using System.Runtime.InteropServices;

namespace InventorMcp.AddIn.Operations;

/// <summary>
/// 	Tells if a person can edit Inventor while a bridge call runs on the main thread.
/// </summary>
/// <remarks>
/// 	Work of a bridge call blocks Inventor's input, unless it runs a message loop (ex. an iLogic message box, a form, a
/// 	pick, <c>DoEvents</c>). Two cheap checks find that case. A modal dialog or form disables the main window of
/// 	Inventor. Any other loop shows as input of a person after the call started while a window of Inventor is in front.
/// 	Input in another program (ex. the client of the model) does not count, because it cannot change a document.
/// 	Both checks can refuse by mistake (ex. a person who moves the mouse over Inventor), and that only asks for consent.
/// </remarks>
internal static class PersonActivityProbe
{
	/// <summary>
	/// 	Says if a person can have changed Inventor since a call started.
	/// </summary>
	/// <param name="mainWindow">
	/// 	The handle of the main window of Inventor, or zero when it is not known.
	/// </param>
	/// <param name="workStartedTick">
	/// 	The <see cref="Environment.TickCount"/> at the start of the call.
	/// </param>
	/// <returns>
	/// 	True when a modal window is open, when a person gave input to Inventor after the start, or when a check failed.
	/// </returns>
	public static bool MayBeActive(IntPtr mainWindow, uint workStartedTick)
	{
		if (mainWindow != IntPtr.Zero && IsWindowEnabled(mainWindow) is false)
			return true;

		LastInputInfo info = new() { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };

		// A failed check keeps the guard on.
		if (GetLastInputInfo(ref info) is false)
			return true;

		if (unchecked((int)(info.dwTime - workStartedTick)) < 0)
			return false;

		IntPtr foreground = GetForegroundWindow();

		return foreground == IntPtr.Zero
			|| GetWindowThreadProcessId(foreground, out uint processId) == 0
			|| processId == (uint)Environment.ProcessId;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct LastInputInfo
	{
		public uint cbSize;
		public uint dwTime;
	}

	[DllImport("user32.dll")]
	private static extern bool IsWindowEnabled(IntPtr windowHandle);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool GetLastInputInfo(ref LastInputInfo info);

	[DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);
}
