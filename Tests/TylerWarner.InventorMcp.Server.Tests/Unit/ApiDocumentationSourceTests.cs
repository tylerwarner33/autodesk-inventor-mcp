using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	<c>inventor_api_lookup</c> reads the documentation beside the server, and without it the file that Inventor installed.
/// </summary>
[Trait("Level", "Unit")]
public sealed class ApiDocumentationSourceTests : IDisposable
{
	private readonly string _root = Directory.CreateTempSubdirectory("InventorMcpApiDocumentation").FullName;

	private string BundledDirectory => Path.Combine(_root, "InventorApi");

	public void Dispose() => Directory.Delete(_root, recursive: true);

	[Fact]
	public void TheCopyBesideTheServerComesFirst()
	{
		string bundled = WriteFile(Path.Combine(BundledDirectory, "2026.xml"));
		string install = Path.Combine(_root, "Inventor 2026");
		_ = WriteFile(Path.Combine(install, "Bin", "Public Assemblies", "Autodesk.Inventor.Interop.xml"));

		string? found = ApiReferenceService.FindDocumentation(2026, BundledDirectory, year => year is 2026 ? install : null);

		Assert.Equal(bundled, found);
	}

	[Fact]
	public void WithoutTheCopyTheInstalledFileIsRead()
	{
		string install = Path.Combine(_root, "Inventor 2027");
		string installed = WriteFile(Path.Combine(install, "Bin", "Public Assemblies", "Autodesk.Inventor.Interop.xml"));

		string? found = ApiReferenceService.FindDocumentation(2027, BundledDirectory, year => year is 2027 ? install : null);

		Assert.Equal(installed, found);
	}

	[Fact]
	public void TheBinFolderIsReadWhenPublicAssembliesHasNoFile()
	{
		string install = Path.Combine(_root, "Inventor 2025");
		string installed = WriteFile(Path.Combine(install, "Bin", "Autodesk.Inventor.Interop.xml"));

		string? found = ApiReferenceService.FindDocumentation(2025, BundledDirectory, year => year is 2025 ? install : null);

		Assert.Equal(installed, found);
	}

	[Fact]
	public void AReleaseThatIsNotInstalledHasNoDocumentation()
	{
		string? found = ApiReferenceService.FindDocumentation(2026, BundledDirectory, static _ => null);

		Assert.Null(found);
	}

	[Fact]
	public void TheAvailableReleasesJoinBothSourcesNewestFirst()
	{
		_ = WriteFile(Path.Combine(BundledDirectory, "2025.xml"));
		string install = Path.Combine(_root, "Inventor 2027");
		_ = WriteFile(Path.Combine(install, "Bin", "Autodesk.Inventor.Interop.xml"));
		string emptyInstall = Path.Combine(_root, "Inventor 2026");
		_ = Directory.CreateDirectory(emptyInstall);

		IReadOnlyList<int> available = ApiReferenceService.AvailableReleases(BundledDirectory, year => year switch
		{
			2026 => emptyInstall,
			2027 => install,
			_ => null
		});

		Assert.Equal([2027, 2025], available);
	}

	private static string WriteFile(string path)
	{
		_ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, "<doc><members /></doc>");
		return path;
	}
}
