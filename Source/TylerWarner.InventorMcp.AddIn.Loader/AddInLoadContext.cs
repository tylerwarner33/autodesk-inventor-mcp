using System.Reflection;
using System.Runtime.Loader;

namespace TylerWarner.InventorMcp.AddIn.Loader;

/// <summary>
/// 	Isolated dependency container for the add-in on Inventor 2025 and 2026, whose early updates cannot isolate it.
/// </summary>
/// <remarks>
/// 	The add-in and its dependencies load here, and only here, so exactly one copy exists in the process.
/// 	A second copy in the default context would win any lookup by name, which is how Roslyn resolves a script's
/// 	globals type, and the globals object would then fail to cast.
/// 	<see cref="Load" /> returns null for anything the add-in's deps.json does not name, so the interop falls back
/// 	to the default context and COM types keep one managed identity.
/// 	References:
/// 	<a href="https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support">
/// 	Microsoft/Tutorials/Plugins
/// 	</a>
/// </remarks>
internal sealed class AddInLoadContext : AssemblyLoadContext
{
	/// <summary>
	/// 	Subfolder holding the add-in builds, below this loader so the default context cannot resolve them.
	/// </summary>
	/// <remarks>
	/// 	It holds one folder for each target framework of the add-in, named for it (ex. "net8.0-windows").
	/// </remarks>
	public const string AddInFolderName = "App";

	private const string TargetFrameworkPrefix = "net";

	/// <summary>
	/// 	Simple name of the add-in assembly inside <see cref="AddInFolderName" />.
	/// </summary>
	public const string AddInAssemblyName = "TylerWarner.InventorMcp.AddIn";

	private static AddInLoadContext? _instance;

	private readonly AssemblyDependencyResolver _resolver;
	private readonly Assembly _addInAssembly;

	private AddInLoadContext(string addInAssemblyPath) : base(AddInAssemblyName)
	{
		_resolver = new AssemblyDependencyResolver(addInAssemblyPath);
		_addInAssembly = LoadFromAssemblyPath(addInAssemblyPath);
	}

	/// <summary>
	/// 	Creates an instance of an add-in type inside the isolated context.
	/// </summary>
	/// <param name="typeFullName">
	/// 	Namespace qualified name of the type, ex. "TylerWarner.InventorMcp.AddIn.StandardAddInServer".
	/// </param>
	/// <returns>
	/// 	The instance created in the isolated context.
	/// </returns>
	public static object CreateIsolatedInstance(string typeFullName)
	{
		_instance ??= Create();

		return _instance._addInAssembly.CreateInstance(typeFullName)
			?? throw new TypeLoadException($"Type '{typeFullName}' was not found in '{_instance._addInAssembly.Location}'.");
	}

	/// <summary>
	/// 	Resolves a managed dependency from the add-in's deps.json, or defers to the default context.
	/// </summary>
	/// <param name="assemblyName">
	/// 	The assembly being resolved.
	/// </param>
	/// <returns>
	/// 	The loaded assembly, or null to fall back to the default context.
	/// </returns>
	protected override Assembly? Load(AssemblyName assemblyName)
	{
		string? assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);

		return assemblyPath is not null
			? LoadFromAssemblyPath(assemblyPath)
			: null;
	}

	/// <summary>
	/// 	Resolves a native dependency from the add-in's deps.json, or defers to the default context.
	/// </summary>
	/// <param name="unmanagedDllName">
	/// 	The native library being resolved.
	/// </param>
	/// <returns>
	/// 	A handle to the loaded library, or <see cref="nint.Zero" /> to fall back to the default context.
	/// </returns>
	protected override nint LoadUnmanagedDll(string unmanagedDllName)
	{
		string? libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);

		return libraryPath is not null
			? LoadUnmanagedDllFromPath(libraryPath)
			: nint.Zero;
	}

	/// <summary>
	/// 	Finds the add-in build for the runtime that Inventor started.
	/// </summary>
	/// <remarks>
	/// 	An update of Inventor 2025 or 2026 can change the runtime (ex. 2026.4 moved from .NET 8 to .NET 10).
	/// 	The highest build that the runtime can run wins, so a later runtime still gets the newest build.
	/// </remarks>
	/// <param name="addInFoldersDirectory">
	/// 	The folder that holds one subfolder for each target framework of the add-in.
	/// </param>
	/// <param name="runtimeVersion">
	/// 	The version of the running runtime, from <see cref="Environment.Version" />.
	/// </param>
	/// <returns>
	/// 	The path of the add-in assembly, or null when no build can run on the runtime.
	/// </returns>
	internal static string? FindAddInAssemblyPath(string addInFoldersDirectory, Version runtimeVersion)
	{
		string? selectedPath = null;
		Version? selectedVersion = null;

		foreach (string directory in Directory.EnumerateDirectories(addInFoldersDirectory))
		{
			Version? frameworkVersion = ReadFrameworkVersion(Path.GetFileName(directory));
			string assemblyPath = Path.Combine(directory, $"{AddInAssemblyName}.dll");

			if (frameworkVersion is null
				|| frameworkVersion.Major > runtimeVersion.Major
				|| (selectedVersion is not null && frameworkVersion <= selectedVersion)
				|| File.Exists(assemblyPath) is false)
			{
				continue;
			}

			selectedPath = assemblyPath;
			selectedVersion = frameworkVersion;
		}

		return selectedPath;
	}

	/// <summary>
	/// 	Reads the runtime version from a target framework folder name.
	/// </summary>
	/// <param name="folderName">
	/// 	A target framework (ex. "net10.0-windows").
	/// </param>
	/// <returns>
	/// 	The version (ex. 10.0), or null when the name is not a target framework.
	/// </returns>
	private static Version? ReadFrameworkVersion(string folderName)
	{
		if (folderName.StartsWith(TargetFrameworkPrefix, StringComparison.OrdinalIgnoreCase) is false)
		{
			return null;
		}

		string versionText = folderName[TargetFrameworkPrefix.Length..].Split('-')[0];

		return Version.TryParse(versionText, out Version? version)
			? version
			: null;
	}

	private static AddInLoadContext Create()
	{
		string loaderDirectory = Path.GetDirectoryName(typeof(AddInLoadContext).Assembly.Location)!;
		string addInFoldersDirectory = Path.Combine(loaderDirectory, AddInFolderName);

		string addInAssemblyPath = (Directory.Exists(addInFoldersDirectory)
				? FindAddInAssemblyPath(addInFoldersDirectory, Environment.Version)
				: null)
			?? throw new FileNotFoundException(
				$"No add-in build for .NET {Environment.Version} was found under '{addInFoldersDirectory}'. Each subfolder of '{AddInFolderName}' must be named for a target framework (ex. 'net8.0-windows') and hold the add-in's full build output for it.",
				addInFoldersDirectory);

		return new AddInLoadContext(addInAssemblyPath);
	}
}
