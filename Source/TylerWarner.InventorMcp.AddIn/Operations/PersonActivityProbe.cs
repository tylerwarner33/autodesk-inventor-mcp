using System.Runtime.InteropServices;

namespace TylerWarner.InventorMcp.AddIn.Operations;

/// <summary>
/// 	Tells if a person can edit Inventor while a bridge call runs on the main thread.
/// </summary>
/// <remarks>
/// 	Work of a bridge call blocks Inventor's input, unless it runs a message loop (ex. an iLogic message box, a form, a
/// 	pick, <c>DoEvents</c>). Cheap checks find that case. A modal dialog or form with an owner disables the main window of
/// 	Inventor. A dialog with no owner (ex. a message box that a rule shows while Inventor is not in front) leaves the main
/// 	window enabled, so a visible top-level window of the main thread that has no owner counts too. Any other loop shows as input of a person after the call started while a window of Inventor is in front.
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

		if (HasOwnerlessWindow(mainWindow))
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

	/// <summary>
	/// 	Says if the calling thread, the main thread of Inventor, shows a top-level window with no owner other than the main
	/// 	window.
	/// </summary>
	private static bool HasOwnerlessWindow(IntPtr mainWindow)
	{
		bool found = false;

		_ = EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
		{
			if (window != mainWindow && IsWindowVisible(window) && GetWindow(window, GwOwner) == IntPtr.Zero)
			{
				found = true;
				return false;
			}

			return true;
		}, IntPtr.Zero);

		return found;
	}

	private const uint GwOwner = 4;

	private delegate bool EnumThreadWindowsCallback(IntPtr window, IntPtr parameter);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool EnumThreadWindows(uint threadId, EnumThreadWindowsCallback callback, IntPtr parameter);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool IsWindowVisible(IntPtr window);

	[DllImport("user32.dll")]
	private static extern IntPtr GetWindow(IntPtr window, uint command);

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
