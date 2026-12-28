using System.Globalization;
using System.Xml.Linq;

using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The source of the installer names each supported Inventor release by hand, in some places.
/// </summary>
/// <remarks>
/// 	<c>Installer/Test-Installer.ps1</c> tests the MSI itself, on a clean PC only.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class InstallerPackageTests
{
	private static readonly XNamespace _wix = "http://wixtoolset.org/schemas/v4/wxs";

	private static readonly XDocument _package =
		XDocument.Load(Path.Combine(TelemetryTagsTests.RepositoryRoot(), "Installer", "Package.wxs"));

	[Fact]
	public void EachSupportedReleaseHasAFeatureItsFilesAndItsManifestSearch()
	{
		Assert.Equal(Expected("AddIn"), Ids("Feature").Where(static id => id.StartsWith("AddIn", StringComparison.Ordinal)));
		Assert.Equal(Expected("AddInFiles"), Ids("ComponentGroup").Where(static id => id.StartsWith("AddInFiles", StringComparison.Ordinal)));
		Assert.Equal(Expected("DEVMANIFEST"), Ids("Property").Where(static id => id.StartsWith("DEVMANIFEST", StringComparison.Ordinal)));
	}

	[Fact]
	public void TheChecksNameEachSupportedRelease()
	{
		string manifestCheck = ConditionOf("StopForDevelopmentManifest");
		string releaseCheck = ConditionOf("StopForNoRelease");

		foreach (int year in InventorReleases.Years)
		{
			Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"(DEVMANIFEST{year} AND &AddIn{year} = 3)"), manifestCheck, StringComparison.Ordinal);
			Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"&AddIn{year} = 3"), releaseCheck, StringComparison.Ordinal);
		}
	}

	[Fact]
	public void TheSignPathConfigurationHasTheNamesOfTheBuild()
	{
		string root = TelemetryTagsTests.RepositoryRoot();
		XNamespace signPath = "http://signpath.io/artifact-configuration/v1";
		XDocument configuration = XDocument.Load(Path.Combine(root, ".signpath", "artifact-configurations", "default.xml"));
		XDocument properties = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
		XElement package = _package.Descendants(_wix + "Package").Single();
		XElement msi = configuration.Descendants(signPath + "msi-file").Single();
		XElement files = configuration.Descendants(signPath + "pe-file-set").Single();

		Assert.Equal((string?)package.Attribute("Name"), (string?)msi.Attribute("subject"));
		Assert.Equal((string?)package.Attribute("Manufacturer"), (string?)msi.Attribute("author"));
		Assert.Equal(properties.Descendants("Product").Single().Value, (string?)files.Attribute("product-name"));
		Assert.Equal(properties.Descendants("Company").Single().Value, (string?)files.Attribute("company-name"));
	}

	private static IEnumerable<string> Expected(string prefix) =>
		InventorReleases.Years.Order().Select(year => string.Create(CultureInfo.InvariantCulture, $"{prefix}{year}"));

	private static IEnumerable<string> Ids(string element) =>
		_package.Descendants(_wix + element).Select(static item => (string?)item.Attribute("Id") ?? string.Empty);

	private static string ConditionOf(string action) =>
		(string?)_package.Descendants(_wix + "Custom").Single(item => (string?)item.Attribute("Action") == action).Attribute("Condition") ?? string.Empty;
}
