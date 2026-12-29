using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	The folders that <see cref="PackageSetup"/> reads and writes.
/// </summary>
/// <param name="PackageFolder">
/// 	The folder of the server that runs now, in the package.
/// </param>
/// <param name="InstallRoot">
/// 	The folder of the installed server. The MSI uses the same one.
/// </param>
/// <param name="AutodeskFolder">
/// 	The <c>Autodesk</c> folder in the roaming application data of the user.
/// </param>
internal sealed record InstallLocations(string PackageFolder, string InstallRoot, string AutodeskFolder)
{
	/// <summary>
	/// 	The name of the add-in folder, of its manifests, and of the bundle that the build makes.
	/// </summary>
	private const string AddInName = "TylerWarner.InventorMcp.AddIn";

	/// <summary>
	/// 	The add-in in the package. A development package has none.
	/// </summary>
	public string PackagedAddIn => Path.Combine(PackageFolder, "AddIn");

	/// <summary>
	/// 	One folder for each installed version, because a running server locks its files.
	/// </summary>
	public string VersionsFolder => Path.Combine(InstallRoot, "Versions");

	/// <summary>
	/// 	A folder link to the installed version, so the entry of a client stays the same after an update.
	/// </summary>
	public string CurrentLink => Path.Combine(InstallRoot, "Current");

	/// <summary>
	/// 	The server that the MSI installs.
	/// </summary>
	public string MsiServer => Path.Combine(InstallRoot, "Server", $"{ServerCommand.AssemblyName}.exe");

	/// <summary>
	/// 	The folder that Inventor searches for add-ins of each release.
	/// </summary>
	public string PluginsFolder => Path.Combine(AutodeskFolder, "ApplicationPlugins");

	/// <summary>
	/// 	The installed add-in. <see cref="Services.InventorInstallations.IsAddInDeployed"/> reads the same folder.
	/// </summary>
	public string AddInFolder => Path.Combine(PluginsFolder, AddInName);

	/// <summary>
	/// 	The old add-in during an update. It is out of the reach of Inventor, which would load it a second time.
	/// </summary>
	public string PreviousAddInFolder => Path.Combine(AutodeskFolder, $"{AddInName}.previous");

	/// <summary>
	/// 	The start of the name of an add-in folder that an uninstall deletes. Nothing puts it back.
	/// </summary>
	public const string RemovedAddInPrefix = $"{AddInName}.deleting-";

	/// <summary>
	/// 	The folders of the current user.
	/// </summary>
	/// <returns>
	/// 	The folders, with the package that this process runs from.
	/// </returns>
	public static InstallLocations OfUser() => new(
		Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TylerWarner", "InventorMcp"),
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk"));

	/// <summary>
	/// 	The manifest of a bundle for one release.
	/// </summary>
	/// <param name="year">
	/// 	The release year, ex. 2025.
	/// </param>
	/// <returns>
	/// 	The file name.
	/// </returns>
	public static string ManifestName(int year) => $"{AddInName}.{year}.addin";

	/// <summary>
	/// 	The manifest that a development build writes for one release.
	/// </summary>
	/// <param name="year">
	/// 	The release year, ex. 2025.
	/// </param>
	/// <returns>
	/// 	The full path.
	/// </returns>
	public string DevelopmentManifest(int year) => Path.Combine(AutodeskFolder, $"Inventor {year}", "Addins", $"{AddInName}.addin");

	/// <summary>
	/// 	The releases that the add-in in the package supports.
	/// </summary>
	/// <returns>
	/// 	The release years, oldest first, or an empty list for a package with no add-in.
	/// </returns>
	public IReadOnlyList<int> PackagedReleases() =>
		[.. InventorReleases.Years.Where(year => File.Exists(Path.Combine(PackagedAddIn, ManifestName(year))))];
}
