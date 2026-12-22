using System.Runtime.InteropServices;

using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.AddIn;

/// <summary>
/// 	Keeps COM from giving a hidden Inventor of the MCP server to another program, which could quit it.
/// </summary>
/// <remarks>
/// 	The server cannot do this in time: a snippet waits until Inventor finished its start.
/// 	A COM request that waited before the add-in loaded still gets this process.
/// 	See <c>Docs/Architecture.md</c>, "A hidden Inventor is a separate process of one session".
/// </remarks>
internal static class ComActivation
{
	/// <summary>
	/// 	Stops new COM activations in this process, only when the server started it hidden.
	/// </summary>
	/// <returns>
	/// 	The HRESULT, or null when the server did not start this process hidden.
	/// </returns>
	public static int? SuspendWhenStartedHidden()
	{
		if (System.Environment.GetEnvironmentVariable(HiddenStart.Variable) is not HiddenStart.Value)
			return null;

		// A program that Inventor starts must not get the variable.
		System.Environment.SetEnvironmentVariable(HiddenStart.Variable, null);

		return CoSuspendClassObjects();
	}

	[DllImport("ole32.dll")]
	private static extern int CoSuspendClassObjects();
}
