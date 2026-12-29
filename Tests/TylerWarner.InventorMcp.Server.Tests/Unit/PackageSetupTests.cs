using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Setup;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The <c>install</c> and <c>uninstall</c> commands, in temporary folders and with no Inventor and no client.
/// </summary>
[Trait("Level", "Unit")]
public sealed class PackageSetupTests : IDisposable
{
	private const string ServerFile = "TylerWarner.InventorMcp.Server.dll";
	private const string FirstVersion = "1.0.0";
	private const string SecondVersion = "1.1.0";

	private static readonly int[] _years = [2025, 2026, 2027];

	private readonly string _folder = Directory.CreateTempSubdirectory("inventor-mcp-package-").FullName;
	private readonly List<string> _registered = [];
	private readonly StringWriter _output = new();
	private readonly InstallLocations _locations;

	private IReadOnlyList<int> _installed = [2025, 2026, 2027];
	private bool _isInventorRunning;
	private bool _clientsSucceed = true;

	public PackageSetupTests()
	{
		_locations = new InstallLocations(Path.Combine(_folder, "package"), Path.Combine(_folder, "Programs", "Vendor", "InventorMcp"), Path.Combine(_folder, "Autodesk"));
		WritePackage(FirstVersion);
	}

	private string Output => _output.ToString();

	private string InstalledServer => Path.Combine(_locations.CurrentLink, ServerFile);

	public void Dispose()
	{
		_output.Dispose();

		// Directory.Delete of the root does not follow a link, but it cannot delete one that leads nowhere on each Windows version.
		SetupFolder.DeleteLink(_locations.CurrentLink);

		foreach (string file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
			File.SetAttributes(file, FileAttributes.Normal);

		Directory.Delete(_folder, recursive: true);
	}

	[Fact]
	public void SetupInstallsTheAddInAndTheServerAndRegistersIt()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));

		Assert.Equal([2025, 2026, 2027], InstalledReleases());
		Assert.Equal(FirstVersion, File.ReadAllText(Path.Combine(_locations.AddInFolder, "Contents", "2026", "App", "addin.dll")));
		Assert.Equal(FirstVersion, File.ReadAllText(InstalledServer));
		Assert.True(File.Exists(Path.Combine(_locations.CurrentLink, "de", "text.dll")));
		Assert.False(Directory.Exists(Path.Combine(_locations.CurrentLink, "AddIn")));
		Assert.Equal([$"add {_locations.CurrentLink}"], _registered);
	}

	[Fact]
	public void SetupInstallsOnlyTheReleasesOnThePc()
	{
		_installed = [2026];

		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		Assert.Equal([2026], InstalledReleases());
	}

	[Fact]
	public void TheSelectionStaysUntilAllIsSelected()
	{
		Assert.Equal(0, Setup(FirstVersion).Install([2026], _output));
		Assert.Equal([2026], InstalledReleases());

		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		Assert.Equal([2026], InstalledReleases());

		Assert.Equal(0, Setup(FirstVersion).Install([], _output));
		Assert.Equal([2025, 2026, 2027], InstalledReleases());
	}

	[Fact]
	public void AnUpdateReplacesBothAndKeepsTheClientPath()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		WritePackage(SecondVersion);
		File.Delete(Path.Combine(_locations.PackagedAddIn, "Contents", "2026", "App", "old.dll"));

		Assert.Equal(0, Setup(SecondVersion).Install(null, _output));

		Assert.Equal(SecondVersion, File.ReadAllText(InstalledServer));
		Assert.Equal(SecondVersion, File.ReadAllText(Path.Combine(_locations.AddInFolder, "Contents", "2026", "App", "addin.dll")));
		Assert.False(File.Exists(Path.Combine(_locations.AddInFolder, "Contents", "2026", "App", "old.dll")));
		Assert.Equal([SecondVersion], Versions());
		Assert.False(Directory.Exists(_locations.PreviousAddInFolder));
		Assert.Equal([$"add {_locations.CurrentLink}", $"add {_locations.CurrentLink}"], _registered);
	}

	[Fact]
	public void AnUpdateWorksWhileTheOldServerRuns()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		WritePackage(SecondVersion);

		using (OpenAsAProgram(Path.Combine(_locations.VersionsFolder, FirstVersion, ServerFile)))
			Assert.Equal(0, Setup(SecondVersion).Install(null, _output));

		Assert.Equal(SecondVersion, File.ReadAllText(InstalledServer));
		Assert.Equal([FirstVersion, SecondVersion], Versions());

		Assert.Equal(0, Setup(SecondVersion).Install(null, _output));
		Assert.Equal([SecondVersion], Versions());
	}

	[Fact]
	public void SetupOfTheSameVersionWorksWhileTheServerRuns()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));

		using (OpenAsAProgram(Path.Combine(_locations.VersionsFolder, FirstVersion, ServerFile)))
			Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
	}

	[Fact]
	public void SetupRepairsADamagedServer()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		File.WriteAllText(InstalledServer, "damaged");

		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		Assert.Equal(FirstVersion, File.ReadAllText(InstalledServer));
	}

	[Fact]
	public void AnAddInInUseStaysComplete()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		WritePackage(SecondVersion);

		using (OpenAsAProgram(Path.Combine(_locations.AddInFolder, "Contents", "2027", "App", "addin.dll")))
			_ = Assert.Throws<InvalidOperationException>(() => Setup(SecondVersion).Install(null, _output));

		Assert.Equal([2025, 2026, 2027], InstalledReleases());
		Assert.Equal(FirstVersion, File.ReadAllText(Path.Combine(_locations.AddInFolder, "Contents", "2025", "App", "addin.dll")));
		Assert.Equal(FirstVersion, File.ReadAllText(InstalledServer));

		Assert.Equal(0, Setup(SecondVersion).Install(null, _output));
		Assert.Equal(SecondVersion, File.ReadAllText(InstalledServer));
	}

	[Fact]
	public void AFailedCopyPutsTheOldAddInBack()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		WritePackage(SecondVersion);

		using (new FileStream(Path.Combine(_locations.PackagedAddIn, "Contents", "2027", "App", "addin.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
			_ = Assert.Throws<IOException>(() => new AddInInstaller(_locations).Install([2025, 2026, 2027], new AddInRecord(SecondVersion, null)));

		Assert.Equal([2025, 2026, 2027], InstalledReleases());
		Assert.Equal(FirstVersion, File.ReadAllText(Path.Combine(_locations.AddInFolder, "Contents", "2025", "App", "addin.dll")));
		Assert.False(Directory.Exists(_locations.PreviousAddInFolder));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void AnInterruptedUpdateIsRepaired(bool hasNewAddIn)
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));

		if (hasNewAddIn)
			SetupFolder.Copy(_locations.AddInFolder, _locations.PreviousAddInFolder);
		else
			Directory.Move(_locations.AddInFolder, _locations.PreviousAddInFolder);

		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		Assert.Equal([2025, 2026, 2027], InstalledReleases());
		Assert.False(Directory.Exists(_locations.PreviousAddInFolder));
	}

	[Fact]
	public void ARunningInventorStopsTheSetup()
	{
		_isInventorRunning = true;

		AssertNothingIsInstalled("Autodesk Inventor is running");
	}

	[Fact]
	public void NoInventorStopsTheSetup()
	{
		_installed = [];

		AssertNothingIsInstalled("No Inventor release was found");
	}

	[Fact]
	public void AnOldSelectionThatIsNotInstalledNowIsExplained()
	{
		Assert.Equal(0, Setup(FirstVersion).Install([2025], _output));
		_installed = [2027];

		Assert.Equal(1, Setup(FirstVersion).Install(null, _output));
		Assert.Contains("Select again with --release", Output, StringComparison.Ordinal);
	}

	[Fact]
	public void AReleaseThatIsNotInstalledStopsTheSetup()
	{
		_installed = [2026];

		AssertNothingIsInstalled("Inventor 2027 is not installed", 2026, 2027);
	}

	[Fact]
	public void APackageWithNoAddInStopsTheSetup()
	{
		Directory.Delete(_locations.PackagedAddIn, recursive: true);

		AssertNothingIsInstalled("This package has no add-in");
	}

	[Fact]
	public void AnInstallOfTheMsiStopsTheSetup()
	{
		_ = Directory.CreateDirectory(Path.GetDirectoryName(_locations.MsiServer)!);
		File.WriteAllText(_locations.MsiServer, "msi");

		AssertNothingIsInstalled("installed with the MSI");
	}

	[Fact]
	public void AnAddInOfAnotherSourceStopsTheSetupAndStays()
	{
		string manifest = Path.Combine(_locations.AddInFolder, InstallLocations.ManifestName(2026));
		_ = Directory.CreateDirectory(_locations.AddInFolder);
		File.WriteAllText(manifest, "other");

		Assert.Equal(1, Setup(FirstVersion).Install(null, _output));
		Assert.Contains("did not install exists", Output, StringComparison.Ordinal);
		Assert.Equal(0, Setup(FirstVersion).Uninstall(_output));
		Assert.Equal("other", File.ReadAllText(manifest));
	}

	[Fact]
	public void ADevelopmentAddInStopsOnlyItsRelease()
	{
		string manifest = _locations.DevelopmentManifest(2025);
		_ = Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
		File.WriteAllText(manifest, "development");

		AssertNothingIsInstalled("A development copy of the add-in is deployed");

		Assert.Equal(0, Setup(FirstVersion).Install([2026], _output));
		Assert.Equal([2026], InstalledReleases());
	}

	[Fact]
	public void TheInstalledServerDoesNotReplaceOrRemoveItself()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		PackageSetup installed = Setup(FirstVersion, _locations with { PackageFolder = _locations.CurrentLink });

		Assert.Equal(1, installed.Install(null, _output));
		Assert.Equal(1, installed.Uninstall(_output));
		Assert.True(File.Exists(InstalledServer));
	}

	[Fact]
	public void AFailedClientIsReportedAndTheServerStays()
	{
		_clientsSucceed = false;

		Assert.Equal(1, Setup(FirstVersion).Install(null, _output));
		Assert.Contains("not each client has it", Output, StringComparison.Ordinal);
		Assert.True(File.Exists(InstalledServer));
	}

	[Fact]
	public void RemoveLeavesNothing()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		Assert.Equal(0, Setup(FirstVersion).Uninstall(_output));

		Assert.Equal($"remove {_locations.CurrentLink}", _registered[^1]);
		Assert.False(Directory.Exists(_locations.AddInFolder));
		Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_folder, "Programs")));
	}

	[Fact]
	public void RemoveWithNothingInstalledChangesNoClient()
	{
		Assert.Equal(0, Setup(FirstVersion).Uninstall(_output));
		Assert.Empty(_registered);
	}

	[Fact]
	public void UninstallStopsWhenAClientKeepsTheEntry()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		_clientsSucceed = false;

		Assert.Equal(1, Setup(FirstVersion).Uninstall(_output));
		Assert.True(File.Exists(InstalledServer));
		Assert.Equal([2025, 2026, 2027], InstalledReleases());
	}

	[Fact]
	public void UninstallChangesNothingWhileAServerRuns()
	{
		Assert.Equal(0, Setup(FirstVersion).Install([2026], _output));

		using (OpenAsAProgram(Path.Combine(_locations.VersionsFolder, FirstVersion, ServerFile)))
			Assert.Equal(1, Setup(FirstVersion).Uninstall(_output));

		Assert.Contains("Nothing changed. The server runs", Output, StringComparison.Ordinal);
		Assert.Equal([2026], InstalledReleases());
		Assert.True(File.Exists(InstalledServer));
		_ = Assert.Single(_registered);
	}

	[Fact]
	public void UninstallStopsWhileInventorRuns()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		_isInventorRunning = true;

		Assert.Equal(1, Setup(FirstVersion).Uninstall(_output));
		Assert.True(File.Exists(InstalledServer));
	}

	[Theory]
	[InlineData(@"\\?\C:\Users\user\AppData\Local\Packages\Claude_abc\LocalCache\Local\Programs", true)]
	[InlineData(@"\\?\C:\Users\user\AppData\Local\Programs", false)]
	[InlineData(@"\\?\D:\Data\Packages\Programs", false)]
	public void ThePrivateFolderOfAnAppIsKnown(string path, bool isPrivate) =>
		Assert.Equal(isPrivate, SetupFolder.IsPrivatePath(path));

	[Fact]
	public void TheProbeForAPrivateFolderLeavesNothing()
	{
		Assert.False(SetupFolder.IsPrivateToApp(Path.Combine(_folder, "new", "deeper")));
		Assert.False(Directory.Exists(Path.Combine(_folder, "new")));
	}

	[Fact]
	public void AFolderIsNotReplacedByALink()
	{
		_ = Directory.CreateDirectory(_locations.CurrentLink);

		_ = Assert.Throws<InvalidOperationException>(() => Setup(FirstVersion).Install(null, _output));
		Assert.True(Directory.Exists(_locations.CurrentLink));
		Assert.False(Directory.Exists(_locations.AddInFolder));
	}

	[Fact]
	public void AFailedLinkKeepsTheOldAddInAndTheOldServer()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		WritePackage(SecondVersion);
		string blocked = $"{_locations.CurrentLink}.new";
		File.WriteAllText(blocked, "a file, so Windows cannot make the link");

		_ = Assert.Throws<InvalidOperationException>(() => Setup(SecondVersion).Install(null, _output));

		Assert.Equal(FirstVersion, File.ReadAllText(Path.Combine(_locations.AddInFolder, "Contents", "2026", "App", "addin.dll")));
		Assert.Equal(FirstVersion, File.ReadAllText(InstalledServer));

		File.Delete(blocked);
		Assert.Equal(0, Setup(SecondVersion).Install(null, _output));
		Assert.Equal(SecondVersion, File.ReadAllText(InstalledServer));
	}

	[Fact]
	public void RemoveAlsoDeletesALinkThatWasNotActivated()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		new ServerInstaller(_locations).Prepare(FirstVersion);

		Assert.Equal(0, Setup(FirstVersion).Uninstall(_output));
		Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_folder, "Programs")));
	}

	[Fact]
	public void WhatAnUninstallCouldNotDeleteDoesNotComeBack()
	{
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));

		// Windows moves a read-only file, but does not delete it. A virus scan can do the same for a moment.
		File.SetAttributes(Path.Combine(_locations.AddInFolder, "Contents", "2026", "App", "addin.dll"), FileAttributes.ReadOnly);

		Assert.Equal(0, Setup(FirstVersion).Uninstall(_output));
		string left = Assert.Single(Directory.GetDirectories(_locations.AutodeskFolder, $"{InstallLocations.RemovedAddInPrefix}*"));
		Assert.Equal(0, Setup(FirstVersion).Uninstall(_output));
		Assert.False(Directory.Exists(_locations.AddInFolder));

		File.SetAttributes(Path.Combine(left, "Contents", "2026", "App", "addin.dll"), FileAttributes.Normal);
		Assert.Equal(0, Setup(FirstVersion).Install(null, _output));
		Assert.Equal([2025, 2026, 2027], InstalledReleases());
		Assert.False(Directory.Exists(left));
	}

	[Theory]
	[InlineData("2025,2026", "--release 2025 --release 2026 --release 2027")]
	[InlineData("2025,2026,2028", "--release all")]
	[InlineData("", "--release 2027")]
	public void TheCommandForAMissingAddInKeepsTheOtherReleases(string deployed, string options)
	{
		InventorRelease[] installed = [.. ((int[])[2025, 2026, 2027, 2028]).Select(year =>
			new InventorRelease(year, year - 1996, "Inventor.exe", deployed.Contains($"{year}", StringComparison.Ordinal)))];

		Assert.Equal($"{SetupCommand.PackageCommand} install {options}", SetupCommand.InstallCommandFor([installed[2]], installed));
	}

	[Theory]
	[InlineData("", null)]
	[InlineData("--force", null)]
	[InlineData("--release all", "")]
	[InlineData("--release 2027 --force --release 2025", "2025,2027")]
	public void SetupOptionsAreRead(string text, string? expected)
	{
		Assert.Null(SetupCommand.ReadSetupOptions(Split(text), out IReadOnlyList<int>? releases, out bool force));
		Assert.Equal(expected, releases is null ? null : string.Join(',', releases));
		Assert.Equal(text.Contains("--force", StringComparison.Ordinal), force);
	}

	[Theory]
	[InlineData("--release", "--release")]
	[InlineData("--release 2019", "2019")]
	[InlineData("--release +2027", "+2027")]
	[InlineData("--release all --release 2027", "all")]
	[InlineData("2027", "2027")]
	public void AWrongSetupOptionIsNamed(string text, string wrong) =>
		Assert.Equal(wrong, SetupCommand.ReadSetupOptions(Split(text), out _, out _));

	[Fact]
	public void RemoveTakesNoRelease()
	{
		Assert.Equal(2, SetupCommand.Run(["uninstall", "--release", "2027"], _output));
		Assert.Contains("Usage:", Output, StringComparison.Ordinal);
	}

	private static string[] Split(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

	/// <summary>
	/// 	Holds a file as Windows holds a loaded assembly: other programs can read it, but cannot delete or move it.
	/// </summary>
	private static FileStream OpenAsAProgram(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read);

	private void AssertNothingIsInstalled(string message, params int[] selection)
	{
		Assert.Equal(1, Setup(FirstVersion).Install(selection.Length == 0 ? null : selection, _output));
		Assert.Contains(message, Output, StringComparison.Ordinal);
		Assert.False(Directory.Exists(_locations.AddInFolder));
		Assert.False(Directory.Exists(_locations.VersionsFolder));
		Assert.Empty(_registered);
	}

	private PackageSetup Setup(string version, InstallLocations? locations = null) => new(
		locations ?? _locations,
		version,
		() => _installed,
		() => _isInventorRunning,
		(folder, _) => Record("add", folder),
		(folder, _) => Record("remove", folder));

	private bool Record(string change, string folder)
	{
		_registered.Add($"{change} {folder}");

		return _clientsSucceed;
	}

	private int[] InstalledReleases() =>
		[.. _years.Where(year => File.Exists(Path.Combine(_locations.AddInFolder, InstallLocations.ManifestName(year))))];

	private string[] Versions() => [.. Directory.GetDirectories(_locations.VersionsFolder).Select(static folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal)];

	private void WritePackage(string version)
	{
		Write(ServerFile, version);
		Write(Path.Combine("de", "text.dll"), version);

		foreach (int year in _years)
		{
			Write(Path.Combine("AddIn", InstallLocations.ManifestName(year)), version);
			Write(Path.Combine("AddIn", "Contents", $"{year}", "App", "addin.dll"), version);
			Write(Path.Combine("AddIn", "Contents", $"{year}", "App", "old.dll"), version);
		}
	}

	private void Write(string relativePath, string text)
	{
		string path = Path.Combine(_locations.PackageFolder, relativePath);
		_ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
	}
}
