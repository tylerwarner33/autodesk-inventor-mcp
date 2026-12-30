namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	Copies the server out of the package, and removes it.
/// </summary>
/// <remarks>
/// 	A client must not start the server with <c>dotnet tool exec</c>. See <c>Docs/Architecture.md</c>, "The install command".
/// </remarks>
/// <param name="locations">
/// 	The folders.
/// </param>
internal sealed class ServerInstaller(InstallLocations locations)
{
	/// <summary>
	/// 	What to tell the user when a server runs and must not.
	/// </summary>
	public const string ServerRuns = "The server runs. Close the AI clients that use it (quit Claude Desktop from the tray), and try again.";

	private static readonly TimeSpan _lockLimit = TimeSpan.FromSeconds(3);

	/// <summary>
	/// 	The time for a server that <c>claude mcp get</c> started to end.
	/// </summary>
	private static readonly TimeSpan _removeLimit = TimeSpan.FromSeconds(10);

	/// <summary>
	/// 	Tells if <see cref="Copy"/> or <see cref="Activate"/> left something.
	/// </summary>
	public bool IsInstalled => Directory.Exists(locations.VersionsFolder) || SetupFolder.IsLink(locations.CurrentLink);

	/// <summary>
	/// 	Tells if a server runs from any installed version.
	/// </summary>
	/// <remarks>
	/// 	Windows refuses a write to an assembly that a program loaded. This opens the file only, and writes nothing.
	/// </remarks>
	/// <returns>
	/// 	True when a server runs.
	/// </returns>
	public bool IsRunning()
	{
		if (Directory.Exists(locations.VersionsFolder) is false)
			return false;

		foreach (string file in Directory.GetFiles(locations.VersionsFolder, $"{ServerCommand.AssemblyName}.dll", SearchOption.AllDirectories))
		{
			try
			{
				using FileStream stream = new(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
			}
			catch (IOException)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// 	Copies the server to the folder of its version. The installed server does not change.
	/// </summary>
	/// <param name="version">
	/// 	The version of the package.
	/// </param>
	/// <exception cref="InvalidOperationException">
	/// 	Other files of the same version exist, and a server runs from them.
	/// </exception>
	public void Copy(string version)
	{
		string target = Path.Combine(locations.VersionsFolder, version);

		if (Directory.Exists(target))
		{
			if (HasSameFiles(target))
				return;

			if (SetupFolder.TryDelete(target, _lockLimit) is false)
				throw new InvalidOperationException($"A server of version {version} runs. Close the AI clients that use it, and try again.");
		}

		// A folder with the name of a version is always complete.
		string temporary = Path.Combine(locations.VersionsFolder, $"{version}.copying");

		if (Directory.Exists(temporary))
			Directory.Delete(temporary, recursive: true);

		SetupFolder.Copy(locations.PackageFolder, temporary, IsServerFile);

		if (SetupFolder.TryMove(temporary, target, _lockLimit) is false)
			throw new InvalidOperationException($"A program uses the new files in '{temporary}'. Try again.");
	}

	/// <summary>
	/// 	Does the part of <see cref="Activate"/> that can fail. The clients still start the old version.
	/// </summary>
	/// <param name="version">
	/// 	The version of the package.
	/// </param>
	/// <exception cref="InvalidOperationException">
	/// 	Windows did not make the link to the version.
	/// </exception>
	public void Prepare(string version) =>
		SetupFolder.PrepareLink(locations.InstallRoot, Path.GetFileName(locations.CurrentLink), Path.Combine(Path.GetFileName(locations.VersionsFolder), version));

	/// <summary>
	/// 	Makes the version of <see cref="Prepare"/> the one that the clients start.
	/// </summary>
	public void Activate() => SetupFolder.ActivateLink(locations.CurrentLink);

	/// <summary>
	/// 	Deletes each other version that no server runs from. A later install deletes the rest.
	/// </summary>
	/// <param name="version">
	/// 	The version to keep.
	/// </param>
	public void DeleteOtherVersions(string version)
	{
		foreach (string folder in Directory.GetDirectories(locations.VersionsFolder))
		{
			if (Path.GetFileName(folder).Equals(version, StringComparison.OrdinalIgnoreCase) is false)
				_ = SetupFolder.TryDelete(folder, TimeSpan.Zero);
		}
	}

	/// <summary>
	/// 	Removes the server that <see cref="Copy"/> and <see cref="Activate"/> made.
	/// </summary>
	/// <returns>
	/// 	False when there is none.
	/// </returns>
	/// <exception cref="InvalidOperationException">
	/// 	A server runs. Nothing changed.
	/// </exception>
	public bool Remove()
	{
		if (IsInstalled is false)
			return false;

		if (Directory.Exists(locations.VersionsFolder) && SetupFolder.TryDelete(locations.VersionsFolder, _removeLimit) is false)
			throw new InvalidOperationException(ServerRuns);

		SetupFolder.DeleteLink(locations.CurrentLink);

		// The folder of the vendor can hold another product.
		foreach (string folder in (string[])[locations.InstallRoot, Path.GetDirectoryName(locations.InstallRoot)!])
		{
			if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() is false)
				Directory.Delete(folder);
		}

		return true;
	}

	private bool IsServerFile(string relativePath) =>
		relativePath.StartsWith($"{Path.GetFileName(locations.PackagedAddIn)}{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) is false;

	private bool HasSameFiles(string target)
	{
		string[] packaged = [.. RelativeFiles(locations.PackageFolder).Where(IsServerFile)];

		return packaged.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(RelativeFiles(target))
			&& packaged.All(file => File.ReadAllBytes(Path.Combine(locations.PackageFolder, file)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(target, file))));
	}

	private static IEnumerable<string> RelativeFiles(string folder) =>
		Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file));
}
