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

	/// <summary>
	/// 	The program that an entry must name for this process.
	/// </summary>
	/// <remarks>
	/// 	<c>dotnet tool install</c> makes a small program that loads .NET itself, so the process is not <c>dotnet.exe</c>.
	/// 	An entry must not name that program: it starts the package, and not the installed copy.
	/// </remarks>
	/// <param name="processPath">
	/// 	The program of this process.
	/// </param>
	/// <param name="runtimeFolder">
	/// 	The folder of the .NET runtime, ex. <c>C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.0</c>.
	/// </param>
	/// <returns>
	/// 	The server itself, or <c>dotnet.exe</c>.
	/// </returns>
	public static string Program(string processPath, string runtimeFolder) =>
		Path.GetFileNameWithoutExtension(processPath) is string name
		&& (name.Equals(AssemblyName, StringComparison.OrdinalIgnoreCase) || name.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
			? processPath
			: Path.GetFullPath(Path.Combine(runtimeFolder, "..", "..", "..", "dotnet.exe"));
}
