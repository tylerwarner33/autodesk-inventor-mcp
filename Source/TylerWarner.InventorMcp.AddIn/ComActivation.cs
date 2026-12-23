using System.Runtime.InteropServices;

using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.AddIn;

/// <summary>
/// 	Keeps COM from giving a hidden Inventor of the MCP server to another program, and finds out when it already did.
/// </summary>
/// <remarks>
/// 	COM gives this process to a program that asks while it loads, also before the add-in loads. That program then calls
/// 	Inventor, and a message filter sees the call. The filter only watches: a refused call breaks the other program.
/// 	COM activations stop only when the watch ends. To stop them earlier makes a request fail that COM works on.
/// 	See <c>.agents/rules/hidden-inventor.md</c>, "COM can give the process to another program".
/// </remarks>
internal sealed class ComActivation : ComActivation.IOleMessageFilter
{
	private const int CallFromOtherProcess = 1;
	private const int ServerCallIsHandled = 0;
	private const int CancelCall = -1;
	private const int WaitDefaultProcess = 2;

	private readonly Action<string> _log;
	private IOleMessageFilter? _inventorFilter;
	private bool _taken;

	private ComActivation(Action<string> log) => _log = log;

	/// <summary>
	/// 	Starts to watch for a call from another program, only when the server started this process hidden.
	/// </summary>
	/// <remarks>
	/// 	Call it on Inventor's main thread, because a message filter belongs to its thread.
	/// </remarks>
	/// <param name="log">
	/// 	Writes a line to the add-in log.
	/// </param>
	/// <returns>
	/// 	The watch, or null when the server did not start this process hidden.
	/// </returns>
	public static ComActivation? StartWhenStartedHidden(Action<string> log)
	{
		if (System.Environment.GetEnvironmentVariable(HiddenStart.Variable) is not HiddenStart.Value)
			return null;

		// A program that Inventor starts must not get the variable.
		System.Environment.SetEnvironmentVariable(HiddenStart.Variable, null);

		ComActivation activation = new(log);
		int watching = CoRegisterMessageFilter(activation, out activation._inventorFilter);

		log($"The MCP server started this Inventor hidden. Watching for another program that gets it through COM (result {watching}).");

		return activation;
	}

	/// <summary>
	/// 	Stops COM from giving this process to a program, and gives Inventor its own message filter back.
	/// </summary>
	/// <remarks>
	/// 	Call it on Inventor's main thread, before the first work of the server, so the filter is not there while the
	/// 	server works.
	/// </remarks>
	public void StopWatching()
	{
		int suspended = CoSuspendClassObjects();
		int restored = CoRegisterMessageFilter(_inventorFilter, out _);

		_log($"COM no longer gives this Inventor to another program (suspend {suspended}, restore {restored}).");
	}

	int IOleMessageFilter.HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr interfaceInfo)
	{
		if (_taken is false && CoGetCallerTID(out _) is CallFromOtherProcess)
		{
			_taken = true;
			System.Environment.SetEnvironmentVariable(HiddenStart.Variable, HiddenStart.Taken);
			_log("Another program got this Inventor through COM while it loaded. The MCP server leaves it to that program.");
		}

		return _inventorFilter?.HandleInComingCall(callType, caller, tickCount, interfaceInfo) ?? ServerCallIsHandled;
	}

	int IOleMessageFilter.RetryRejectedCall(IntPtr callee, int tickCount, int rejectType) =>
		_inventorFilter?.RetryRejectedCall(callee, tickCount, rejectType) ?? CancelCall;

	int IOleMessageFilter.MessagePending(IntPtr callee, int tickCount, int pendingType) =>
		_inventorFilter?.MessagePending(callee, tickCount, pendingType) ?? WaitDefaultProcess;

	[DllImport("ole32.dll")]
	private static extern int CoSuspendClassObjects();

	[DllImport("ole32.dll")]
	private static extern int CoGetCallerTID(out int threadId);

	[DllImport("ole32.dll")]
	private static extern int CoRegisterMessageFilter(IOleMessageFilter? filter, out IOleMessageFilter? previous);

	/// <summary>
	/// 	The COM interface <c>IMessageFilter</c>.
	/// </summary>
	[ComImport]
	[Guid("00000016-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IOleMessageFilter
	{
		[PreserveSig]
		int HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr interfaceInfo);

		[PreserveSig]
		int RetryRejectedCall(IntPtr callee, int tickCount, int rejectType);

		[PreserveSig]
		int MessagePending(IntPtr callee, int tickCount, int pendingType);
	}
}
