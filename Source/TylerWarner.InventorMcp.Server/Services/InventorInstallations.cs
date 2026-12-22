using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

using TylerWarner.InventorMcp.Contracts;

using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	An installed Inventor release the add-in supports.
/// </summary>
/// <param name="Year">
/// 	Release year, ex. 2025.
/// </param>
/// <param name="SoftwareVersion">
/// 	Autodesk's internal version, ex. 29 for 2025.
/// </param>
/// <param name="ExecutablePath">
/// 	Full path of <c>Inventor.exe</c>.
/// </param>
/// <param name="AddInDeployed">
/// 	True when a manifest for this release exists, so Inventor loads the bridge add-in when it starts.
/// </param>
internal sealed record InventorRelease(int Year, int SoftwareVersion, string ExecutablePath, bool AddInDeployed)
{
	/// <summary>
	/// 	The name the user sees, ex. "Autodesk Inventor 2025".
	/// </summary>
	/// <remarks>
	/// 	Built from the year, because the registry's product name changes with the edition.
	/// </remarks>
	public string DisplayName => $"Autodesk Inventor {Year}";
}

/// <summary>
/// 	An <c>Inventor.exe</c> process in the user's Windows session.
/// </summary>
/// <param name="ProcessId">
/// 	Process identifier.
/// </param>
/// <param name="ExecutablePath">
/// 	Full path of the executable, or null when Windows refuses to tell.
/// </param>
/// <param name="StartTime">
/// 	Local start time, or null when Windows refuses to tell.
/// </param>
/// <param name="HasMainWindow">
/// 	False for a hidden instance, ex. one started through COM with <c>/Embedding</c>.
/// </param>
/// <param name="ReleaseYear">
/// 	The release, read from the file version of the executable, or null when Windows refuses the path.
/// </param>
/// <param name="IsAutomation">
/// 	True for a process that a program started through COM. See <see cref="AutomationProcess"/>.
/// </param>
internal sealed record RunningInventor(int ProcessId, string? ExecutablePath, DateTime? StartTime, bool HasMainWindow, int? ReleaseYear, bool IsAutomation = false);

/// <summary>
/// 	Finds the Inventor releases installed on this machine, and the Inventor processes running now.
/// </summary>
/// <param name="logger">
/// 	The server log.
/// </param>
/// <param name="findInstalled">
/// 	Lists the installed releases. Null reads the machine registry. Only a test passes it.
/// </param>
/// <param name="findRunning">
/// 	Lists the Inventor processes of a release, or of every release for null. Null for <see cref="FindRunning"/>. Only a
/// 	test passes it.
/// </param>
/// <param name="findDefaultYear">
/// 	Finds the default release. Null reads the registry. Only a test passes it.
/// </param>
internal sealed partial class InventorInstallations(
	ILogger<InventorInstallations> logger,
	Func<IReadOnlyList<InventorRelease>>? findInstalled = null,
	Func<int?, IReadOnlyList<RunningInventor>>? findRunning = null,
	Func<int?>? findDefaultYear = null)
{
	private const string AddInName = "TylerWarner.InventorMcp.AddIn";

	private readonly ILogger<InventorInstallations> _logger = logger;
	private readonly Func<IReadOnlyList<InventorRelease>>? _findInstalled = findInstalled;
	private readonly Func<int?, IReadOnlyList<RunningInventor>> _findRunning = findRunning ?? FindRunning;
	private readonly Func<int?> _findDefaultYear = findDefaultYear ?? ReadDefaultYear;

	/// <summary>
	/// 	Finds the release that Windows opens for an Inventor file.
	/// </summary>
	/// <remarks>
	/// 	Inventor makes the release that ran last the default. A hidden start does that too.
	/// </remarks>
	/// <returns>
	/// 	The release year, or null when Inventor recorded none, or one that the add-in does not support.
	/// </returns>
	public int? DefaultYear() => _findDefaultYear();

	/// <summary>
	/// 	Lists the Inventor processes of a release, the same as <see cref="FindRunning"/>.
	/// </summary>
	/// <param name="releaseYear">
	/// 	Keeps only the processes of this release, or null for every release.
	/// </param>
	/// <returns>
	/// 	The running processes, or an empty list.
	/// </returns>
	public IReadOnlyList<RunningInventor> Running(int? releaseYear) => _findRunning(releaseYear);

	/// <summary>
	/// 	Lists the supported releases installed on this machine, oldest first.
	/// </summary>
	/// <returns>
	/// 	The installed releases, with whether the add-in is deployed for each.
	/// </returns>
	public IReadOnlyList<InventorRelease> FindInstalled()
	{
		if (_findInstalled is not null)
			return _findInstalled();

		// Inventor is 64-bit only, so its keys live in the 64-bit view whatever the server's own bitness.
		using RegistryKey localMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

		List<InventorRelease> releases = [];

		foreach (int year in InventorReleases.Years)
		{
			_ = InventorReleases.TryGetSoftwareVersion(year, out int softwareVersion);

			using RegistryKey? key = localMachine.OpenSubKey($@"SOFTWARE\Autodesk\Inventor\RegistryVersion{softwareVersion}.0");

			if (key?.GetValue("InstallLocation") is not string installLocation || string.IsNullOrWhiteSpace(installLocation))
				continue;

			// Inventor LT does not load add-ins, so it can never host the bridge.
			if (key.GetValue("ProductName") is string productName && productName.Contains(" LT ", StringComparison.Ordinal))
			{
				LogLiteReleaseIgnored(productName);
				continue;
			}

			string executablePath = Path.Combine(installLocation, "Bin", "Inventor.exe");

			if (File.Exists(executablePath) is false)
			{
				LogExecutableMissing(year, installLocation, executablePath);
				continue;
			}

			releases.Add(new InventorRelease(year, softwareVersion, executablePath, IsAddInDeployed(year)));
		}

		return releases;
	}

	/// <summary>
	/// 	Lists the path of <c>Inventor.exe</c> for each supported release that the machine registry names.
	/// </summary>
	/// <remarks>
	/// 	The install locations are in <c>HKEY_LOCAL_MACHINE</c>, which only an administrator can change.
	/// </remarks>
	/// <returns>
	/// 	The paths, or an empty list.
	/// </returns>
	public static IReadOnlyList<string> RegisteredExecutablePaths()
	{
		List<string> paths = [];

		foreach (int year in InventorReleases.Years)
		{
			if (RegisteredInstallLocation(year) is string installLocation)
				paths.Add(Path.GetFullPath(Path.Combine(installLocation, "Bin", "Inventor.exe")));
		}

		return paths;
	}

	/// <summary>
	/// 	Reads the install folder of one release from the machine registry.
	/// </summary>
	/// <param name="year">
	/// 	Release year, ex. 2025.
	/// </param>
	/// <returns>
	/// 	The folder that holds <c>Bin</c>, or null when the release is not installed or not supported.
	/// </returns>
	public static string? RegisteredInstallLocation(int year)
	{
		if (InventorReleases.TryGetSoftwareVersion(year, out int softwareVersion) is false)
			return null;

		using RegistryKey localMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
		using RegistryKey? key = localMachine.OpenSubKey($@"SOFTWARE\Autodesk\Inventor\RegistryVersion{softwareVersion}.0");

		return key?.GetValue("InstallLocation") is string installLocation && string.IsNullOrWhiteSpace(installLocation) is false
			? installLocation
			: null;
	}

	/// <summary>
	/// 	Reads the default release that Inventor records, first for the user and then for the machine.
	/// </summary>
	/// <remarks>
	/// 	Only the version is read. The same key has the path of the program, but any program of the user can change it, so
	/// 	that path must never start.
	/// </remarks>
	private static int? ReadDefaultYear()
	{
		foreach (RegistryHive hive in (RegistryHive[])[RegistryHive.CurrentUser, RegistryHive.LocalMachine])
		{
			using RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
			using RegistryKey? key = root.OpenSubKey(@"SOFTWARE\Autodesk\Inventor\Current Version");

			if (key?.GetValue("RegistryVersion") is string registryVersion)
				return ParseRegistryVersion(registryVersion);
		}

		return null;
	}

	/// <summary>
	/// 	Reads the release year from the name of a version key, ex. "RegistryVersion29.0".
	/// </summary>
	/// <param name="registryVersion">
	/// 	The name of the key.
	/// </param>
	/// <returns>
	/// 	The release year, or null when the text names no release that the add-in supports.
	/// </returns>
	internal static int? ParseRegistryVersion(string registryVersion)
	{
		const string Prefix = "RegistryVersion";

		return registryVersion.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
			&& Version.TryParse(registryVersion.AsSpan(Prefix.Length), out Version? version)
			&& InventorReleases.TryGetYear(version.Major, out int year)
				? year
				: null;
	}

	/// <summary>
	/// 	Lists the <c>Inventor.exe</c> processes in the user's Windows session.
	/// </summary>
	/// <remarks>
	/// 	Other users' sessions are left out, because their Inventor cannot be the one this user means.
	/// 	A process of unknown release stays in a filtered list, because it can be the release asked for.
	/// </remarks>
	/// <param name="releaseYear">
	/// 	Keeps only the processes of this release, or null for every release.
	/// </param>
	/// <returns>
	/// 	The running processes, or an empty list.
	/// </returns>
	public static IReadOnlyList<RunningInventor> FindRunning(int? releaseYear = null)
	{
		int sessionId = Process.GetCurrentProcess().SessionId;

		List<RunningInventor> running = [];

		foreach (Process process in Process.GetProcessesByName("Inventor"))
		{
			using (process)
			{
				if (process.SessionId != sessionId)
					continue;

				string? executablePath = TryRead(() => process.MainModule?.FileName);
				int? processRelease = ReadReleaseYear(executablePath);

				if (releaseYear is not null && processRelease is not null && processRelease != releaseYear)
					continue;

				running.Add(new RunningInventor(
					process.Id,
					executablePath,
					TryRead<DateTime?>(() => process.StartTime),
					TryRead(() => process.MainWindowHandle != IntPtr.Zero),
					processRelease,
					AutomationProcess.IsAutomation(process.Id)));
			}
		}

		return running;
	}

	/// <summary>
	/// 	True when a bundle or development manifest exists for the release.
	/// </summary>
	/// <remarks>
	/// 	The paths match <c>InventorBundleDir</c> and <c>InventorAddinsDir</c> in <c>TylerWarner.InventorMcp.AddIn.csproj</c>.
	/// </remarks>
	internal static bool IsAddInDeployed(int year)
	{
		string applicationData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

		string bundleManifest = Path.Combine(applicationData, "Autodesk", "ApplicationPlugins", AddInName, $"{AddInName}.{year}.addin");
		string developmentManifest = Path.Combine(applicationData, "Autodesk", $"Inventor {year}", "Addins", $"{AddInName}.addin");

		return File.Exists(bundleManifest) || File.Exists(developmentManifest);
	}

	/// <summary>
	/// 	Maps the major part of the file version of <c>Inventor.exe</c> to the release.
	/// </summary>
	private static int? ReadReleaseYear(string? executablePath)
	{
		if (executablePath is null)
			return null;

		try
		{
			return InventorReleases.TryGetYear(FileVersionInfo.GetVersionInfo(executablePath).FileMajorPart, out int year) ? year : null;
		}
		catch (FileNotFoundException)
		{
			return null;
		}
	}

	/// <summary>
	/// 	Reads a process property Windows can refuse, ex. the module of an elevated process.
	/// </summary>
	private static T? TryRead<T>(Func<T> read)
	{
		try
		{
			return read();
		}
		catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
		{
			return default;
		}
	}
}
