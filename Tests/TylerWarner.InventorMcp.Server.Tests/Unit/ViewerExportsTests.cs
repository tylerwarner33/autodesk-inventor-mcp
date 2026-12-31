using System.Text;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Contracts.Models;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The SVF exports of the model viewer: one folder for each model, which files the file tool sends, and the cleanup.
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
	public void TheExportKeepsOnlyTheFilesThatTheViewerReadsAndTheListOfFilesAndDeletesTheWorkFolder()
	{
		string exportId = WriteExport();

		Assert.Equal(
			["0.pf", "files.txt", "model.svf", "objects_ids.json.gz"],
			Directory.EnumerateFiles(Path.Combine(_root, exportId)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
		Assert.Equal([exportId], Directory.EnumerateDirectories(_root).Select(Path.GetFileName));
	}

	[Fact]
	public void ANewExportOfAModelReplacesTheEarlierOne()
	{
		const string documentName = @"C:\Models\Grid.iam";
		string first = WriteExport(documentName);
		string second = WriteExport(documentName.ToUpperInvariant(), pf: [4, 5, 6, 7]);

		Assert.Equal(first, second);
		_ = Assert.Single(Directory.EnumerateDirectories(_root));
		Assert.Equal(4, ViewerExports.FindModel(second)!.Files.Single(static file => file.Path == "0.pf").Bytes);
		Assert.NotEqual(first, ViewerExports.ExportIdFor(@"C:\Models\Grid2.iam"));
	}

	[Fact]
	public void AFailedExportKeepsTheEarlierOne()
	{
		string exportId = WriteExport(@"C:\Models\Grid.iam");
		string workFolder = ViewerExports.NewWorkFolder(exportId);
		Directory.CreateDirectory(Path.Combine(workFolder, "output"));

		Assert.Null(ViewerExports.Replace(exportId, workFolder, []));
		Assert.NotNull(ViewerExports.FindModel(exportId));
		Assert.False(Directory.Exists(workFolder));
	}

	[Fact]
	public void TheEarlierExportIsUnchangedOnlyWhileNoFileOfTheModelChanged()
	{
		string folder = Directory.CreateDirectory(_root).FullName;
		string assembly = WriteModelFile(folder, "Grid.iam");
		string part = WriteModelFile(folder, "Block.ipt");
		_ = WriteExport(assembly, files: [assembly, part]);

		Assert.NotNull(ViewerExports.FindUnchanged(assembly));

		// The assembly file does not change when one of its parts changes.
		File.SetLastWriteTimeUtc(part, DateTime.UtcNow + TimeSpan.FromMinutes(1));
		Assert.Null(ViewerExports.FindUnchanged(assembly));

		File.Delete(part);
		Assert.Null(ViewerExports.FindUnchanged(assembly));
	}

	[Fact]
	public void AnExportWithNoListOfFilesIsNeverUnchanged()
	{
		string assembly = WriteModelFile(Directory.CreateDirectory(_root).FullName, "Grid.iam");
		_ = WriteExport(assembly, files: []);

		Assert.Null(ViewerExports.FindUnchanged(assembly));
	}

	[Fact]
	public void AnExportFromAModelWithUnsavedChangesIsNeverUnchanged()
	{
		string assembly = WriteModelFile(Directory.CreateDirectory(_root).FullName, "Grid.iam");
		string exportId = WriteExport(assembly, files: [assembly], fromUnsavedModel: true);

		Assert.NotNull(ViewerExports.FindModel(exportId));
		Assert.Null(ViewerExports.FindUnchanged(assembly));
		Assert.DoesNotContain("unsaved.txt", ViewerExports.FindModel(exportId)!.Files.Select(static file => file.Path));

		// A later export from a saved model is reused again.
		_ = WriteExport(assembly, files: [assembly]);
		Assert.NotNull(ViewerExports.FindUnchanged(assembly));
	}

	[Fact]
	public void EachExportOfTheSameModelGetsItsOwnWorkFolder()
	{
		string exportId = ViewerExports.ExportIdFor(@"C:\Models\Grid.iam");
		string first = ViewerExports.NewWorkFolder(exportId);
		string second = ViewerExports.NewWorkFolder(exportId);
		_ = Directory.CreateDirectory(Path.Combine(first, "output", "1"));

		Assert.NotEqual(first, second);
		Assert.False(Directory.Exists(second));
		Assert.Null(ViewerExports.Replace(exportId, second, []));
		Assert.True(Directory.Exists(first));
	}

	[Fact]
	public void TwoExportsOfTheSameModelAtTheSameTimeBothFinish()
	{
		const string documentName = @"C:\Models\Grid.iam";
		string exportId = ViewerExports.ExportIdFor(documentName);
		string first = WriteWorkFolder(exportId, [1, 2, 3]);
		string second = WriteWorkFolder(exportId, [4, 5, 6, 7]);

		Assert.NotNull(ViewerExports.Replace(exportId, first, []));
		Assert.NotNull(ViewerExports.Replace(exportId, second, []));
		Assert.Equal(4, ViewerExports.FindModel(exportId)!.Files.Single(static file => file.Path == "0.pf").Bytes);
		Assert.Equal([exportId], Directory.EnumerateDirectories(_root).Select(Path.GetFileName));
	}

	[Fact]
	public void AnEarlierExportThatIsInUseStaysAndTheReplaceFailsWithAnIoException()
	{
		string exportId = WriteExport(@"C:\Models\Grid.iam");
		string workFolder = WriteWorkFolder(exportId, [9, 9]);

		using (new FileStream(Path.Combine(_root, exportId, "0.pf"), FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			_ = Assert.ThrowsAny<IOException>(() => ViewerExports.Replace(exportId, workFolder, []));
		}

		Assert.Equal(3, ViewerExports.FindModel(exportId)!.Files.Single(static file => file.Path == "0.pf").Bytes);
		Assert.False(Directory.Exists(workFolder));
	}

	[Fact]
	public async Task TheFileToolRefusesTheListOfFiles()
	{
		string exportId = WriteExport(files: [@"C:\Models\Grid.iam"]);

		CallToolResult result = await InventorTool.ViewFileAsync(exportId, "files.txt", TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
	}

	[Fact]
	public void OnlyTheExportsAndWorkFoldersOlderThanTheLifetimeAreDeleted()
	{
		DateTime old = DateTime.UtcNow - ViewerExports.Lifetime - TimeSpan.FromHours(1);
		string oldExport = WriteExport();
		string recent = WriteExport();
		Directory.SetLastWriteTimeUtc(Path.Combine(_root, oldExport), old);
		string work = Directory.CreateDirectory(Path.Combine(_root, ViewerExports.ExportIdFor("stopped") + ".new")).FullName;
		Directory.SetLastWriteTimeUtc(work, old);
		string uniqueWork = Directory.CreateDirectory(ViewerExports.NewWorkFolder(ViewerExports.ExportIdFor("stopped"))).FullName;
		Directory.SetLastWriteTimeUtc(uniqueWork, old);
		string other = Directory.CreateDirectory(Path.Combine(_root, "not-an-export")).FullName;
		Directory.SetLastWriteTimeUtc(other, old);

		ViewerExports.DeleteOld(DateTimeOffset.UtcNow);

		Assert.False(Directory.Exists(Path.Combine(_root, oldExport)));
		Assert.False(Directory.Exists(work));
		Assert.False(Directory.Exists(uniqueWork));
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

	/// <summary>
	/// 	The panel of Claude Desktop calls a server process that chose no Inventor, so the panel names the process.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TheExportGoesToTheProcessOfThePanelAndKeepsTheChoiceOfTheOtherTools(bool hidden)
	{
		string assembly = WriteModelFile(Directory.CreateDirectory(_root).FullName, "Grid.iam");
		string exportId = WriteExport(assembly, files: [assembly]);
		await using TestPipeServer inventor = new();
		inventor.Listen();
		ReleaseSelection shared = SelectionWithASecondInventor(inventor, hidden);
		await using BridgeClient sharedClient = ClientOf(shared);
		ReleaseSelection viewer = SelectionWithASecondInventor(inventor, hidden);
		await using ViewerBridge bridge = new(sharedClient, ClientOf(viewer), viewer, new HiddenInventorJobs(NullLogger<HiddenInventorJobs>.Instance));

		Task<CallToolResult> export = InventorTool.ViewExportAsync(bridge, Installed(), TimeProvider.System, assembly, Environment.ProcessId, viewId: "panel", cancellationToken: TestContext.Current.CancellationToken);
		TestConnection connection = await inventor.AcceptAsync();
		TestRequest request = await connection.ReadRequestAsync();
		await connection.RespondAsync(request.Id, new ExecutionResult(true, "{\"reuse\":true}", "String", [], [], null, null, 1));
		CallToolResult result = await export;

		Assert.NotEqual(true, result.IsError);
		Assert.Contains(exportId, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
		Assert.Null(shared.Chosen);
		Assert.Null(shared.ChosenProcessId);
		Assert.False(sharedClient.IsConnected);

		// The host builds the panel again. The model comes back with no Inventor, until one of its files changes.
		CallToolResult again = await ReopenAsync(bridge, assembly, "panel");
		Assert.NotEqual(true, again.IsError);
		Assert.Contains(exportId, Assert.IsType<TextContentBlock>(Assert.Single(again.Content)).Text, StringComparison.Ordinal);

		AssertRefused("not-loaded", await ReopenAsync(bridge, assembly, "another panel"));

		File.SetLastWriteTimeUtc(assembly, DateTime.UtcNow + TimeSpan.FromMinutes(1));
		AssertRefused("model-changed", await ReopenAsync(bridge, assembly, "panel"));

		static Task<CallToolResult> ReopenAsync(ViewerBridge bridge, string documentName, string viewId) =>
			InventorTool.ViewExportAsync(bridge, Installed(), TimeProvider.System, documentName, viewId: viewId, reopen: true, cancellationToken: TestContext.Current.CancellationToken);

		static void AssertRefused(string code, CallToolResult result)
		{
			Assert.True(result.IsError);
			Assert.Contains(code, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
		}
	}

	[Theory]
	[InlineData(null)]
	[InlineData(int.MaxValue)]
	public async Task TheExportUsesTheInventorOfTheOtherToolsWhenTheProcessOfThePanelIsNotKnownOrClosed(int? processId)
	{
		await using TestPipeServer inventor = new();
		inventor.Listen();
		ReleaseSelection shared = SelectionWithASecondInventor(inventor, hidden: false);
		await using BridgeClient sharedClient = ClientOf(shared);
		ReleaseSelection viewer = SelectionWithASecondInventor(inventor, hidden: false);
		await using ViewerBridge bridge = new(sharedClient, ClientOf(viewer), viewer, new HiddenInventorJobs(NullLogger<HiddenInventorJobs>.Instance));

		CallToolResult result = await InventorTool.ViewExportAsync(bridge, Installed(), TimeProvider.System, @"C:\Models\Grid.iam", processId, cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("release-required", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
	}

	/// <summary>
	/// 	The panel then offers to start the release of the model, and the older Inventor gets no request.
	/// </summary>
	[Fact]
	public async Task AnInventorThatIsOlderThanTheFileCountsAsNotRunning()
	{
		string part = WriteInventorFile("Grid.ipt", "2026.1");
		await using TestPipeServer inventor = new(releaseYear: 2025);
		inventor.Listen();
		ReleaseSelection shared = SelectionOf(inventor);
		await using BridgeClient sharedClient = ClientOf(shared);
		ReleaseSelection viewer = SelectionOf(inventor);
		await using ViewerBridge bridge = new(sharedClient, ClientOf(viewer), viewer, new HiddenInventorJobs(NullLogger<HiddenInventorJobs>.Instance));

		Task<CallToolResult> export = InventorTool.ViewExportAsync(bridge, Installed(), TimeProvider.System, part, int.MaxValue, cancellationToken: TestContext.Current.CancellationToken);
		TestConnection connection = await inventor.AcceptAsync();
		CallToolResult result = await export.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains(BridgeErrorCodes.NotRunning, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
		Assert.Equal(0, connection.QueuedRequests);
	}

	[Theory]
	[InlineData("2025.4")]
	[InlineData(null)]
	public async Task AnInventorThatCanOpenTheFileGetsTheExport(string? savedBy)
	{
		string part = WriteInventorFile("Grid.ipt", savedBy);
		_ = WriteExport(part, files: [part]);
		await using TestPipeServer inventor = new(releaseYear: 2025);
		inventor.Listen();
		ReleaseSelection shared = SelectionOf(inventor);
		await using BridgeClient sharedClient = ClientOf(shared);
		ReleaseSelection viewer = SelectionOf(inventor);
		await using ViewerBridge bridge = new(sharedClient, ClientOf(viewer), viewer, new HiddenInventorJobs(NullLogger<HiddenInventorJobs>.Instance));

		Task<CallToolResult> export = InventorTool.ViewExportAsync(bridge, Installed(), TimeProvider.System, part, int.MaxValue, cancellationToken: TestContext.Current.CancellationToken);
		TestConnection connection = await inventor.AcceptAsync();
		TestRequest request = await connection.ReadRequestAsync();
		await connection.RespondAsync(request.Id, new ExecutionResult(true, "{\"reuse\":true}", "String", [], [], null, null, 1));

		Assert.NotEqual(true, (await export).IsError);
	}

	[Fact]
	public void TheViewerStartsTheReleaseThatHadTheModel()
	{
		string part = WriteModelFile(Directory.CreateDirectory(_root).FullName, "Grid.ipt");

		Assert.Equal(2026, InventorTool.ReleaseForViewer(Installed(), part, 2026).Year);
	}

	/// <summary>
	/// 	An older release cannot open the file, and a release with no add-in cannot export it.
	/// </summary>
	[Theory]
	[InlineData(null)]
	[InlineData(2024)]
	[InlineData(2027)]
	public void TheViewerStartsNoOtherRelease(int? release)
	{
		string part = WriteModelFile(Directory.CreateDirectory(_root).FullName, "Grid.ipt");

		InventorBridgeException exception = Assert.Throws<InventorBridgeException>(() => InventorTool.ReleaseForViewer(Installed(), part, release));
		Assert.Equal("viewer-inventor-failed", exception.Code);
	}

	[Theory]
	[InlineData("Part1")]
	[InlineData(@"C:\Models\Not There.ipt")]
	public async Task TheViewerStartsNoInventorForAModelThatIsNotAFile(string documentName)
	{
		await using TestPipeServer inventor = new();
		ReleaseSelection shared = SelectionWithASecondInventor(inventor, hidden: false);
		await using BridgeClient sharedClient = ClientOf(shared);
		ReleaseSelection viewer = SelectionWithASecondInventor(inventor, hidden: false);
		await using ViewerBridge bridge = new(sharedClient, ClientOf(viewer), viewer, new HiddenInventorJobs(NullLogger<HiddenInventorJobs>.Instance));

		CallToolResult result = await InventorTool.ViewExportAsync(bridge, Installed(), TimeProvider.System, documentName, processId: null, release: 2026, startInventor: true, cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("viewer-inventor-failed", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
	}

	/// <summary>
	/// 	With no Inventor, the panel shows for a saved file and offers to start the release that can open it.
	/// </summary>
	[Theory]
	[InlineData("2025.4", null, null, 2025)]
	[InlineData("2026", null, null, 2026)]
	[InlineData("2017.3", null, null, 2025)]
	[InlineData(null, null, null, 2027)]
	[InlineData("2025.4", 2026, null, 2026)]
	[InlineData("2025.4", null, "2026,2027", 2026)]
	public async Task ThePanelShowsWithNoInventorForASavedFile(string? savedBy, int? chosen, string? listed, int expected)
	{
		string part = WriteInventorFile("Grid.ipt", savedBy);

		CallToolResult result = await ViewWithNoInventorAsync(part, chosen, listed);

		Assert.NotEqual(true, result.IsError);
		Assert.NotNull(result.Meta);
		Assert.Equal(expected, (int?)result.Meta[ModelViewer.ReleaseKey]);
		Assert.Equal(part, (string?)result.Meta[ModelViewer.ViewerKey]?["documentName"]);
		Assert.Equal("part", (string?)result.Meta[ModelViewer.ViewerKey]?["type"]);
		Assert.True((bool?)result.Meta[ModelViewer.ViewerKey]?["startsInventor"]);
	}

	/// <summary>
	/// 	A start makes its release the default one, so the viewer keeps the default one when that can open the file.
	/// </summary>
	[Theory]
	[InlineData("2025.4", 2027, null, 2027)]
	[InlineData("2026.1", 2025, null, 2026)]
	[InlineData("2025.4", 2027, "2025,2026", 2025)]
	[InlineData(null, 2025, null, 2027)]
	public async Task ThePanelStartsTheDefaultReleaseWhenItCanOpenTheFile(string? savedBy, int defaultYear, string? listed, int expected)
	{
		CallToolResult result = await ViewWithNoInventorAsync(WriteInventorFile("Grid.ipt", savedBy), chosen: null, listed, defaultYear);

		Assert.Equal(expected, (int?)result.Meta?[ModelViewer.ReleaseKey]);
	}

	/// <summary>
	/// 	An Inventor that loads, has no add-in, or was not chosen can hold unsaved changes of the model.
	/// </summary>
	[Fact]
	public async Task ThePanelDoesNotSayThatNoInventorRunsWhileOneOfTheUserRuns()
	{
		CallToolResult result = await ViewWithNoInventorAsync(WriteInventorFile("Grid.ipt", "2025.4"), chosen: null, listed: null, running: Running(isAutomation: false));

		Assert.True(result.IsError);
		Assert.Null(result.Meta);
	}

	[Fact]
	public async Task ThePanelShowsWhileOnlyAnInventorOfAnotherProgramRuns()
	{
		CallToolResult result = await ViewWithNoInventorAsync(WriteInventorFile("Grid.ipt", "2025.4"), chosen: null, listed: null, running: Running(isAutomation: true));

		Assert.NotEqual(true, result.IsError);
	}

	[Fact]
	public async Task ThePanelStartsNoInventorForAnUnchangedExport()
	{
		string part = WriteInventorFile("Grid.ipt", "2025.4");
		_ = WriteExport(part, files: [part]);

		CallToolResult result = await ViewWithNoInventorAsync(part, chosen: null, listed: null);

		Assert.False((bool?)result.Meta?[ModelViewer.ViewerKey]?["startsInventor"]);
		Assert.Contains("starts no Inventor", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
	}

	/// <summary>
	/// 	No panel that cannot load: an older release cannot open the file, and only a running Inventor knows the others.
	/// </summary>
	[Theory]
	[InlineData("Grid.ipt", "2026.1", 2025)]
	[InlineData("Grid.ipt", "2028", null)]
	[InlineData("Grid.idw", "2025.4", null)]
	[InlineData(null, null, null)]
	public async Task WithNoInventorTheViewFailsForAModelThatNoReleaseCanShow(string? name, string? savedBy, int? chosen)
	{
		CallToolResult result = await ViewWithNoInventorAsync(name is null ? null : WriteInventorFile(name, savedBy), chosen, listed: null);

		Assert.True(result.IsError);
		Assert.Contains(BridgeErrorCodes.NotRunning, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
	}

	/// <summary>
	/// 	The text can be across two blocks of the read, at an odd offset, or after other text with the same words.
	/// </summary>
	[Theory]
	[InlineData(0)]
	[InlineData(4705)]
	[InlineData((1024 * 1024) - 10)]
	[InlineData((1024 * 1024) + 5)]
	[InlineData(3 * 1024 * 1024)]
	public void TheReleaseOfAFileIsFoundAtAnyPlace(int offset)
	{
		string file = Path.Combine(Directory.CreateDirectory(_root).FullName, "Grid.ipt");
		File.WriteAllBytes(file, [.. new byte[offset], .. Encoding.Unicode.GetBytes("Test (Build 1)"), 0, 0, .. Encoding.Unicode.GetBytes("2026.2 (Build 302288020, 288B)"), .. new byte[100]]);

		Assert.Equal(2026, InventorFileRelease.Read(file));
	}

	public void Dispose()
	{
		ViewerExports.Root = _previousRoot;

		if (Directory.Exists(_root))
			Directory.Delete(_root, recursive: true);
	}

	/// <summary>
	/// 	An automatic selection that sees the test pipe, and an Inventor of a different release.
	/// </summary>
	private static ReleaseSelection SelectionWithASecondInventor(TestPipeServer inventor, bool hidden) => new(
		inventor.Prefix,
		environmentValue: string.Empty,
		listPipes: () => [inventor.PipeName, BridgeProtocol.PipeNameFor(2027, Environment.ProcessId + 1, inventor.Prefix)],
		inSession: static _ => true,
		isAutomation: _ => hidden,
		isAddInDeployed: static _ => true);

	private static ReleaseSelection SelectionOf(TestPipeServer inventor) => new(
		inventor.Prefix,
		environmentValue: string.Empty,
		listPipes: () => [inventor.PipeName],
		inSession: static _ => true,
		isAutomation: static _ => false,
		isAddInDeployed: static _ => true);

	private static RunningInventor Running(bool isAutomation) => new(1234, ExecutablePath: null, StartTime: null, HasMainWindow: isAutomation is false, ReleaseYear: 2025, isAutomation);

	/// <summary>
	/// 	The installed releases: 2026 has the add-in, and 2027 does not. The path starts nothing.
	/// </summary>
	private static InventorInstallations Installed() => new(
		NullLogger<InventorInstallations>.Instance,
		static () => [new InventorRelease(2026, 30, @"C:\Not There\Inventor.exe", AddInDeployed: true), new InventorRelease(2027, 31, @"C:\Not There\Inventor.exe", AddInDeployed: false)],
		static _ => []);

	private static async Task<CallToolResult> ViewWithNoInventorAsync(string? documentName, int? chosen, string? listed, int? defaultYear = null, RunningInventor? running = null)
	{
		ReleaseSelection selection = new(
			"InventorMcp.Tests.None",
			environmentValue: listed ?? string.Empty,
			listPipes: static () => [],
			isAddInDeployed: static _ => true);

		if (chosen is not null)
			selection.Choose(chosen);

		InventorInstallations installations = new(
			NullLogger<InventorInstallations>.Instance,
			static () => [.. InventorReleases.Years.Select(static year => new InventorRelease(year, year - 1996, @"C:\Not There\Inventor.exe", AddInDeployed: true))],
			_ => running is null ? [] : [running],
			() => defaultYear);

		await using BridgeClient client = ClientOf(selection);

		return await InventorTool.ViewAsync(client, selection, installations, documentName, TestContext.Current.CancellationToken);
	}

	/// <summary>
	/// 	Writes a file with the text of the release that saved it, or with no such text.
	/// </summary>
	private string WriteInventorFile(string name, string? savedBy)
	{
		string file = WriteModelFile(Directory.CreateDirectory(_root).FullName, name);
		File.WriteAllBytes(file, [.. new byte[600], .. Encoding.Unicode.GetBytes(savedBy is null ? "no release" : $"{savedBy} (Build 294407000, 407)")]);
		File.SetLastWriteTimeUtc(file, DateTime.UtcNow - TimeSpan.FromHours(1));

		return file;
	}

	private static BridgeClient ClientOf(ReleaseSelection selection) => new(
		NullLogger<BridgeClient>.Instance, new FakeDialogs(), TimeProvider.System, selection, static () => DialogSettings.Defaults, static _ => null, static _ => [], static _ => true, static _ => true);

	/// <summary>
	/// 	Writes a file of a model, saved one hour before the export.
	/// </summary>
	private static string WriteModelFile(string folder, string name)
	{
		string file = Path.Combine(folder, name);
		File.WriteAllText(file, "model");
		File.SetLastWriteTimeUtc(file, DateTime.UtcNow - TimeSpan.FromHours(1));

		return file;
	}

	/// <summary>
	/// 	Writes an export as the export tool does: a work folder, then <see cref="ViewerExports.Replace"/>.
	/// </summary>
	private static string WriteExport(string? documentName = null, byte[]? pf = null, string[]? files = null, bool fromUnsavedModel = false)
	{
		string exportId = ViewerExports.ExportIdFor(documentName ?? Guid.NewGuid().ToString("N"));
		string folder = WriteWorkFolder(exportId, pf);
		Assert.NotNull(ViewerExports.Replace(exportId, folder, files ?? [], fromUnsavedModel));

		return exportId;
	}

	/// <summary>
	/// 	Writes the layout of the SVF translator in a new work folder: the model in <c>output\1</c>, and files that the
	/// 	viewer does not read.
	/// </summary>
	private static string WriteWorkFolder(string exportId, byte[]? pf)
	{
		string folder = ViewerExports.NewWorkFolder(exportId);
		string model = Directory.CreateDirectory(Path.Combine(folder, "output", "1")).FullName;

		File.WriteAllText(Path.Combine(folder, "model.collaboration"), "not for the viewer");
		File.WriteAllText(Path.Combine(folder, "output", "bubble.json"), "{}");
		File.WriteAllText(Path.Combine(model, "model.svf"), "svf");
		File.WriteAllBytes(Path.Combine(model, "0.pf"), pf ?? [1, 2, 3]);
		File.WriteAllText(Path.Combine(model, "objects_ids.json.gz"), "ids");
		File.WriteAllText(Path.Combine(model, "properties.db"), "db");
		File.WriteAllText(Path.Combine(model, "lmv.log"), "");

		return folder;
	}
}
