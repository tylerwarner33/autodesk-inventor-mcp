namespace TylerWarner.InventorMcp.Contracts;

/// <summary>
/// 	How the server tells the add-in that it started this Inventor hidden.
/// </summary>
/// <remarks>
/// 	The command line cannot tell it, because another program can start Inventor with <c>/Automation</c> too, and then
/// 	expects to get it through COM.
/// </remarks>
public static class HiddenStart
{
	/// <summary>
	/// 	The environment variable of the Inventor process.
	/// </summary>
	public const string Variable = "INVENTORMCP_HIDDEN_START";

	/// <summary>
	/// 	The value of the variable.
	/// </summary>
	public const string Value = "1";
}
