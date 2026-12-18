namespace TylerWarner.InventorMcp.Contracts;

/// <summary>
/// 	The folder of each user where the server and the add-in keep their settings, logs and files.
/// </summary>
/// <remarks>
/// 	The add-in loader cannot reference this assembly, because the loader is the only assembly in the default load
/// 	context.
/// 	<c>StartupLog</c> in the loader has its own copy of the path, and it must stay the same as <see cref="FullPath"/>.
/// </remarks>
public static class DataFolder
{
	/// <summary>
	/// 	The full path of the folder.
	/// </summary>
	public static string FullPath { get; } = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"TylerWarner",
		"InventorMcp");

	/// <summary>
	/// 	The path with a variable in place of the user's folder, for a text that the model or a log can see.
	/// </summary>
	/// <remarks>
	/// 	The full path holds the user name.
	/// </remarks>
	public const string DisplayPath = @"%LOCALAPPDATA%\TylerWarner\InventorMcp";
}
