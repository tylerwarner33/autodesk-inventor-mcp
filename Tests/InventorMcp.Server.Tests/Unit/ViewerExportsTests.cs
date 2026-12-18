using InventorMcp.Server.McpTools;
using InventorMcp.Server.Services;

using ModelContextProtocol.Protocol;

namespace InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The SVF exports of the model viewer: which files the file tool sends, and which it refuses.
/// </summary>
/// <remarks>
/// 	Each test sets <see cref="ViewerExports.Root"/>, so all the tests that use it are in this class, which runs its
/// 	tests one at a time.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class ViewerExportsTests : IDisposable
{
	private readonly string _previousRoot = ViewerExports.Root;

	private readonly string _root = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", "Viewer-" + Guid.NewGuid().ToString("N"));

	public ViewerExportsTests() => ViewerExports.Root = _root;

	[Fact]
	public void TheModelIsTheSvfFileAndListsOnlyTheFilesThatTheViewerReads()
	{
		string exportId = WriteExport();

		ViewerModel model = Assert.IsType<ViewerModel>(ViewerExports.FindModel(exportId));

		Assert.Equal("model.svf", model.Entry);
		Assert.Equal(["0.pf", "model.svf", "objects_ids.json.gz"], model.Files.Select(static file => file.Path));
		Assert.Equal(3, model.Files.Single(static file => file.Path == "0.pf").Bytes);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("..")]
	[InlineData("0123456789ABCDEF0123456789ABCDEF")]
	[InlineData("0123456789abcdef0123456789abcdef")]
	public void AnIdThatIsNotAnExportFindsNoModel(string? exportId) => Assert.Null(ViewerExports.FindModel(exportId));

	[Theory]
	[InlineData("../model.collaboration")]
	[InlineData("..\\model.collaboration")]
	[InlineData("../../../other.txt")]
	[InlineData("properties.db")]
	[InlineData("lmv.log")]
	[InlineData("missing.pf")]
	[InlineData("")]
	public void APathOutsideTheModelOrNotForTheViewerIsRefused(string path)
	{
		ViewerModel model = ViewerExports.FindModel(WriteExport())!;

		Assert.Null(ViewerExports.ResolveFile(model, path));
	}

	[Fact]
	public void AFullPathIsRefused()
	{
		ViewerModel model = ViewerExports.FindModel(WriteExport())!;

		Assert.Null(ViewerExports.ResolveFile(model, Path.Combine(model.Folder, "0.pf")));
	}

	[Fact]
	public void OnlyTheExportsOlderThanTheLifetimeAreDeleted()
	{
		string old = WriteExport();
		string recent = WriteExport();
		Directory.SetLastWriteTimeUtc(Path.Combine(_root, old), DateTime.UtcNow - ViewerExports.Lifetime - TimeSpan.FromHours(1));
		string other = Directory.CreateDirectory(Path.Combine(_root, "not-an-export")).FullName;
		Directory.SetLastWriteTimeUtc(other, DateTime.UtcNow - ViewerExports.Lifetime - TimeSpan.FromHours(1));

		ViewerExports.DeleteOld(DateTimeOffset.UtcNow);

		Assert.False(Directory.Exists(Path.Combine(_root, old)));
		Assert.True(Directory.Exists(Path.Combine(_root, recent)));
		Assert.True(Directory.Exists(other));
	}

	[Fact]
	public async Task TheFileToolSendsTheBytesAsBase64()
	{
		string exportId = WriteExport();

		CallToolResult result = await InventorTool.ViewFileAsync(exportId, "0.pf", TestContext.Current.CancellationToken);

		Assert.NotEqual(true, result.IsError);
		Assert.Equal(Convert.ToBase64String([1, 2, 3]), Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
	}

	[Fact]
	public async Task TheFileToolRefusesAFileThatTheViewerDoesNotRead()
	{
		string exportId = WriteExport();

		CallToolResult result = await InventorTool.ViewFileAsync(exportId, "../model.collaboration", TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("file-not-found", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
	}

	[Fact]
	public async Task TheFileToolRefusesAnExportThatDoesNotExist()
	{
		CallToolResult result = await InventorTool.ViewFileAsync(Guid.NewGuid().ToString("N"), "0.pf", TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("export-not-found", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
	}

	public void Dispose()
	{
		ViewerExports.Root = _previousRoot;

		if (Directory.Exists(_root))
			Directory.Delete(_root, recursive: true);
	}

	/// <summary>
	/// 	Writes an export with the layout of the SVF translator: the model in <c>output\1</c>, and files that the viewer
	/// 	does not read.
	/// </summary>
	private static string WriteExport()
	{
		(string exportId, string folder) = ViewerExports.NewExport();
		string model = Directory.CreateDirectory(Path.Combine(folder, "output", "1")).FullName;

		File.WriteAllText(Path.Combine(folder, "model.collaboration"), "not for the viewer");
		File.WriteAllText(Path.Combine(folder, "output", "bubble.json"), "{}");
		File.WriteAllText(Path.Combine(model, "model.svf"), "svf");
		File.WriteAllBytes(Path.Combine(model, "0.pf"), [1, 2, 3]);
		File.WriteAllText(Path.Combine(model, "objects_ids.json.gz"), "ids");
		File.WriteAllText(Path.Combine(model, "properties.db"), "db");
		File.WriteAllText(Path.Combine(model, "lmv.log"), "");

		return exportId;
	}
}
