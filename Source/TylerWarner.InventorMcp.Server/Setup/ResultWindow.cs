using System.Runtime.InteropServices;

using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	The window that shows the result of a <see cref="SetupCommand"/> on the last page of the installer.
/// </summary>
/// <remarks>
/// 	The installer discards the output of a command that it runs from a page.
/// 	Without the window, a user whose Claude Desktop runs gets no entry and no message.
/// </remarks>
internal static class ResultWindow
{
	private const uint RetryCancelButtons = 0x5;
	private const uint WarningIcon = 0x30;
	private const uint InformationIcon = 0x40;
	private const uint SetForeground = 0x10000;
	private const uint TopMost = 0x40000;
	private const int RetryButton = 4;

	/// <summary>
	/// 	Shows the result, and waits for the user.
	/// </summary>
	/// <param name="text">
	/// 	The output of the command.
	/// </param>
	/// <param name="succeeded">
	/// 	False adds a Retry button.
	/// </param>
	/// <returns>
	/// 	True when the user wants to try again.
	/// </returns>
	public static bool Show(string text, bool succeeded)
	{
		uint style = SetForeground | TopMost | (succeeded ? InformationIcon : RetryCancelButtons | WarningIcon);

		return MessageBox(IntPtr.Zero, text.Trim(), ServerIdentity.Title, style) == RetryButton;
	}

	[DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
	private static extern int MessageBox(IntPtr owner, string text, string caption, uint style);
}
