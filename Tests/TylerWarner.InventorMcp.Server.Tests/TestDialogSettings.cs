using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests;

/// <summary>
/// 	Dialog settings for the tests, built from the embedded defaults and a user file, with no file on disk.
/// </summary>
internal static class TestDialogSettings
{
	private static readonly Lazy<string> _defaultText = new(ReadDefaultText);

	/// <summary>
	/// 	The embedded defaults with a user file.
	/// </summary>
	/// <param name="userText">
	/// 	The text of the user file.
	/// </param>
	/// <returns>
	/// 	The settings.
	/// </returns>
	public static DialogSettings WithUserFile(string userText) =>
		DialogSettings.Create(_defaultText.Value, userText);

	private static string ReadDefaultText()
	{
		using Stream stream = typeof(DialogSettings).Assembly.GetManifestResourceStream("TylerWarner.InventorMcp.Server.DialogSettings.json")!;
		using StreamReader reader = new(stream);

		return reader.ReadToEnd();
	}
}
