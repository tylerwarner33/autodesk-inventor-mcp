using System.Globalization;

using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	The <c>install</c> and <c>uninstall</c> commands of the package from nuget.org.
/// </summary>
/// <remarks>
/// 	Each check of <c>Installer/Package.wxs</c> is also here. Keep the two the same.
/// </remarks>
/// <param name="locations">
/// 	The folders.
/// </param>
/// <param name="version">
/// 	The version of the package.
/// </param>
/// <param name="findInstalled">
/// 	Lists the years of the installed Inventor releases.
/// </param>
/// <param name="isInventorRunning">
/// 	Tells if an Inventor of the user runs.
/// </param>
/// <param name="register">
/// 	Adds the server to the clients. It gets the folder that holds the server, and returns false when a client failed.
/// </param>
/// <param name="unregister">
/// 	Removes the server from the clients, in the same way.
/// </param>
internal sealed class PackageSetup(
	InstallLocations locations,
	string version,
	Func<IReadOnlyList<int>> findInstalled,
	Func<bool> isInventorRunning,
	Func<string, TextWriter, bool> register,
	Func<string, TextWriter, bool> unregister)
{
	private const string InventorRuns = "Autodesk Inventor is running. Save your work, close Inventor, and try again.";

	private readonly AddInInstaller _addIn = new(locations);
	private readonly ServerInstaller _server = new(locations);

	/// <summary>
	/// 	Installs or updates the server and the add-in.
	/// </summary>
	/// <param name="selection">
	/// 	The releases that get the add-in. An empty list selects each installed one, and null keeps the last selection.
	/// </param>
	/// <param name="output">
	/// 	The text for the user.
	/// </param>
	/// <returns>
	/// 	0 when all is done, or 1.
	/// </returns>
	public int Install(IReadOnlyList<int>? selection, TextWriter output)
	{
		IReadOnlyList<int>? selected = selection is null ? _addIn.ReadRecord()?.Releases : selection.Count == 0 ? null : selection;
		IReadOnlyList<int> installed = findInstalled();
		IReadOnlyList<int> releases = selected is null ? installed : [.. selected.Where(installed.Contains)];

		if (Obstacle(selection, installed, releases) is string obstacle)
		{
			output.WriteLine($"Nothing changed. {obstacle}");

			return 1;
		}

		_server.Copy(version);

		// Before the add-in changes, so a failure leaves the old add-in with the old server.
		_server.Prepare(version);
		_addIn.Install(releases, new AddInRecord(version, selected));
		output.WriteLine($"Add-in {version}: installed for Inventor {Join(releases)}.");
		_server.Activate();
		output.WriteLine($"Server {version}: installed in {locations.CurrentLink}.");
		_server.DeleteOtherVersions(version);

		if (register(locations.CurrentLink, output) is false)
		{
			output.WriteLine("The server is installed, but not each client has it. Correct the problem above, and run the same command again.");

			return 1;
		}

		output.WriteLine("Done. Start Inventor, and start a new session of your AI client.");

		return 0;
	}

	/// <summary>
	/// 	Removes the client entries, the add-in and the server. The settings and the logs stay.
	/// </summary>
	/// <param name="output">
	/// 	The text for the user.
	/// </param>
	/// <returns>
	/// 	0 when nothing is left, or 1.
	/// </returns>
	public int Uninstall(TextWriter output)
	{
		if (IsRunFromInstall())
		{
			output.WriteLine($"Nothing changed. This server cannot uninstall itself. Run: {SetupCommand.PackageCommand} uninstall");

			return 1;
		}

		if (isInventorRunning())
		{
			output.WriteLine($"Nothing changed. {InventorRuns}");

			return 1;
		}

		// Before any change, or a running server leaves the rest removed and itself installed.
		if (_server.IsRunning())
		{
			output.WriteLine($"Nothing changed. {ServerInstaller.ServerRuns}");

			return 1;
		}

		// First, because an entry with no server shows an error in the client at each start.
		if (_server.IsInstalled && unregister(locations.CurrentLink, output) is false)
		{
			output.WriteLine("The add-in and the server stay, because a client still has the entry. Correct the problem above, and run the same command again.");

			return 1;
		}

		output.WriteLine(_addIn.Remove() ? "Add-in: removed." : "Add-in: none that this command installed.");
		output.WriteLine(_server.Remove() ? "Server: removed." : "Server: none that this command installed.");
		output.WriteLine($"The settings and the logs stay in {DataFolder.FullPath}.");

		return 0;
	}

	private string? Obstacle(IReadOnlyList<int>? selection, IReadOnlyList<int> installed, IReadOnlyList<int> releases)
	{
		if (IsRunFromInstall())
			return $"This is the installed server. Run: {SetupCommand.PackageCommand} install";

		IReadOnlyList<int> packaged = locations.PackagedReleases();

		if (packaged.Count == 0)
			return "This package has no add-in. It is a development build. See Docs/Development.md.";

		if (selection?.FirstOrDefault(year => installed.Contains(year) is false) is int missing and not 0)
			return $"Inventor {missing} is not installed. Installed: {(installed.Count == 0 ? "none" : Join(installed))}.";

		if (releases.Count == 0)
		{
			return installed.Count == 0
				? $"No Inventor release was found that the add-in supports ({Join(packaged)})."
				: $"No release that you selected before is installed now. Select again with --release. Installed: {Join(installed)}.";
		}

		if (releases.FirstOrDefault(year => packaged.Contains(year) is false) is int unsupported and not 0)
			return $"This package has no add-in for Inventor {unsupported}.";

		if (isInventorRunning())
			return InventorRuns;

		if (File.Exists(locations.MsiServer))
			return "The server is installed with the MSI. Uninstall 'TylerWarner Inventor MCP Server' in the Windows settings first.";

		if (_addIn.HasOtherAddIn)
			return $"A copy of the add-in that this command did not install exists. Remove the folder '{locations.AddInFolder}' first.";

		// Inventor would load the add-in two times.
		if (releases.Select(locations.DevelopmentManifest).FirstOrDefault(File.Exists) is string development)
			return $"A development copy of the add-in is deployed. Remove '{development}' first, or select other releases with --release.";

		return SetupFolder.IsPrivateToApp(locations.InstallRoot) || SetupFolder.IsPrivateToApp(locations.PluginsFolder)
			? "The app that runs this terminal keeps a private copy of the application data, so Inventor would not see the add-in. Run the command in Windows Terminal or PowerShell."
			: null;
	}

	private bool IsRunFromInstall() =>
		locations.PackageFolder.StartsWith(locations.InstallRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

	private static string Join(IReadOnlyList<int> years) =>
		string.Join(", ", years.Select(static year => year.ToString(CultureInfo.InvariantCulture)));
}
