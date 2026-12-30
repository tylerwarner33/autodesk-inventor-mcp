namespace TylerWarner.InventorMcp.Server.Bridge;

/// <summary>
/// 	Tells the other server processes of this Windows session that an Inventor hangs in a call of this one.
/// </summary>
/// <remarks>
/// 	Claude Desktop runs two server processes against one Inventor.
/// 	The signal is a named Windows object and not a file, because Windows removes it when its process ends.
/// 	A file of a server that crashed would refuse the calls to an Inventor that works.
/// 	The name comes from the pipe, which has the release and the process id.
/// </remarks>
internal static class HungInventorSignal
{
	/// <summary>
	/// 	Sets the signal until the result is disposed.
	/// </summary>
	/// <param name="pipeName">
	/// 	The pipe of the Inventor.
	/// </param>
	/// <returns>
	/// 	The signal, or null when Windows refused it. Only this process then knows about the hang.
	/// </returns>
	public static IDisposable? Set(string pipeName)
	{
		try
		{
			return new EventWaitHandle(initialState: false, EventResetMode.ManualReset, NameOf(pipeName));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
		{
			return null;
		}
	}

	/// <summary>
	/// 	Tells if a server process holds the signal.
	/// </summary>
	/// <param name="pipeName">
	/// 	The pipe of the Inventor.
	/// </param>
	public static bool IsSet(string pipeName)
	{
		try
		{
			if (EventWaitHandle.TryOpenExisting(NameOf(pipeName), out EventWaitHandle? signal) is false)
				return false;

			signal.Dispose();

			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private static string NameOf(string pipeName) => $@"Local\{pipeName}.NotResponding";
}
