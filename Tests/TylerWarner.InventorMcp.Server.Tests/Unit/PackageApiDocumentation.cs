using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The API documentation of the interop packages, copied beside the tests.
/// </summary>
/// <remarks>
/// 	The server reads the file that each installed Inventor has, and CI has no Inventor.
/// 	The test project copies <c>InventorApi\&lt;year&gt;.xml</c> from the packages (see its <c>.csproj</c>).
/// </remarks>
internal static class PackageApiDocumentation
{
	private static readonly string _directory = Path.Combine(AppContext.BaseDirectory, "InventorApi");

	/// <summary>
	/// 	Finds the package copy of one release.
	/// </summary>
	/// <param name="releaseYear">
	/// 	Release year, ex. 2025.
	/// </param>
	/// <returns>
	/// 	The full path of the file, or null when the tests have no copy for the release.
	/// </returns>
	public static string? Find(int releaseYear)
	{
		string path = Path.Combine(_directory, $"{releaseYear}.xml");
		return File.Exists(path) ? path : null;
	}

	/// <summary>
	/// 	Makes a lookup service that reads the package copies.
	/// </summary>
	/// <returns>
	/// 	The service.
	/// </returns>
	public static ApiReferenceService CreateService() => new(NullLogger<ApiReferenceService>.Instance, Find);
}
