namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	The command that a client runs to start the server.
/// </summary>
/// <param name="Command">
/// 	The full path of the program.
/// </param>
/// <param name="Arguments">
/// 	The arguments of the program.
/// </param>
internal sealed record ServerCommand(string Command, params IReadOnlyList<string> Arguments)
{
	/// <summary>
	/// 	The name of the server files, with no extension.
	/// </summary>
	public const string AssemblyName = "TylerWarner.InventorMcp.Server";

	/// <summary>
	/// 	The file of the server. An entry that names it starts this server.
	/// </summary>
	public string ServerFile => Arguments.Count == 0 ? Command : Arguments[0];

	/// <summary>
	/// 	The command that starts the server from a folder.
	/// </summary>
	/// <param name="folder">
	/// 	The folder that holds the server.
	/// </param>
	/// <param name="processPath">
	/// 	The program of this process: the server itself after an install with the MSI, or <c>dotnet.exe</c>.
	/// </param>
	/// <returns>
	/// 	The program only, or <c>dotnet.exe</c> with the server file.
	/// </returns>
	public static ServerCommand For(string folder, string processPath) =>
		Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
			? new ServerCommand(processPath, Path.Combine(folder, $"{AssemblyName}.dll"))
			: new ServerCommand(processPath);
}
