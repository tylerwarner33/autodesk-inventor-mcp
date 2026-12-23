using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	<c>inventor_api_lookup</c> reads the documentation file that each installed Inventor has.
/// </summary>
[Trait("Level", "Unit")]
public sealed class ApiDocumentationSourceTests : IDisposable
{
	private readonly string _root = Directory.CreateTempSubdirectory("InventorMcpApiDocumentation").FullName;

	public void Dispose() => Directory.Delete(_root, recursive: true);

	[Fact]
	public void ThePublicAssembliesFileIsRead()
	{
		string install = Path.Combine(_root, "Inventor 2027");
		string installed = WriteFile(Path.Combine(install, "Bin", "Public Assemblies", "Autodesk.Inventor.Interop.xml"));
		_ = WriteFile(Path.Combine(install, "Bin", "Autodesk.Inventor.Interop.xml"));

		string? found = ApiReferenceService.FindDocumentation(2027, year => year is 2027 ? install : null);

		Assert.Equal(installed, found);
	}

	[Fact]
	public void TheBinFolderIsReadWhenPublicAssembliesHasNoFile()
	{
		string install = Path.Combine(_root, "Inventor 2025");
		string installed = WriteFile(Path.Combine(install, "Bin", "Autodesk.Inventor.Interop.xml"));

		string? found = ApiReferenceService.FindDocumentation(2025, year => year is 2025 ? install : null);

		Assert.Equal(installed, found);
	}

	[Fact]
	public void AReleaseThatIsNotInstalledHasNoDocumentation()
	{
		string? found = ApiReferenceService.FindDocumentation(2026, static _ => null);

		Assert.Null(found);
	}

	[Fact]
	public void TheAvailableReleasesAreTheInstalledReleasesWithAFileNewestFirst()
	{
		string install2025 = Path.Combine(_root, "Inventor 2025");
		_ = WriteFile(Path.Combine(install2025, "Bin", "Autodesk.Inventor.Interop.xml"));
		string install2027 = Path.Combine(_root, "Inventor 2027");
		_ = WriteFile(Path.Combine(install2027, "Bin", "Public Assemblies", "Autodesk.Inventor.Interop.xml"));
		string emptyInstall = Path.Combine(_root, "Inventor 2026");
		_ = Directory.CreateDirectory(emptyInstall);

		IReadOnlyList<int> available = ApiReferenceService.AvailableReleases(year => ApiReferenceService.FindDocumentation(year, release => release switch
		{
			2025 => install2025,
			2026 => emptyInstall,
			2027 => install2027,
			_ => null
		}));

		Assert.Equal([2027, 2025], available);
	}

	[Fact]
	public void TheTestsHaveThePackageCopyOfEachRelease()
	{
		IReadOnlyList<int> available = ApiReferenceService.AvailableReleases(PackageApiDocumentation.Find);

		Assert.Equal([2027, 2026, 2025], available);
	}

	[Theory]
	[InlineData(2025)]
	[InlineData(2019)]
	public async Task AReleaseThatIsNotInstalledGivesAnErrorAndNoOtherRelease(int release)
	{
		await using TestBridge bridge = new();
		ApiReferenceService service = new(NullLogger<ApiReferenceService>.Instance, static year => year is 2027 ? PackageApiDocumentation.Find(year) : null);

		JsonElement result = JsonSerializer.SerializeToElement(InventorTool.ApiLookup(service, bridge.Client, "ExtrudeFeatures", inventorRelease: release));

		Assert.Equal("documentation-not-found", result.GetProperty("error").GetString());
		Assert.Equal(2027, result.GetProperty("installedReleases").EnumerateArray().Single().GetInt32());
		Assert.Empty(service.FindNear("ExtrudeFeatures", "Item2", 5, release).NearMembers);
		Assert.NotEmpty(Assert.IsAssignableFrom<IReadOnlyList<ApiMember>>(InventorTool.ApiLookup(service, bridge.Client, "ExtrudeFeatures", inventorRelease: 2027)));
	}

	[Fact]
	public async Task ALookupWithNoInventorGivesAnError()
	{
		await using TestBridge bridge = new();
		ApiReferenceService service = new(NullLogger<ApiReferenceService>.Instance, static _ => null);

		JsonElement result = JsonSerializer.SerializeToElement(InventorTool.ApiLookup(service, bridge.Client, "ExtrudeFeatures"));

		Assert.Equal("documentation-not-found", result.GetProperty("error").GetString());
		Assert.Empty(result.GetProperty("installedReleases").EnumerateArray());
	}

	private static string WriteFile(string path)
	{
		_ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, "<doc><members /></doc>");
		return path;
	}
}
