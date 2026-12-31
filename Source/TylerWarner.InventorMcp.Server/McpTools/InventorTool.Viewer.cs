using System.ComponentModel;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <remarks>
/// 	The model viewer. <c>inventor_view</c> shows the panel with the document and a Load button, and changes nothing.
/// 	When the user clicks Load, the panel calls <c>inventor_view_export</c>, which exports the document to SVF with the
/// 	SVF translator of Inventor (2025 and later), then calls <c>inventor_view_file</c> for each file that the viewer reads.
/// 	The export writes only to the server's own folder, which deletes itself, like <c>Results</c>, so the three tools are
/// 	read-only. The export tool sends the earlier export of the model when no file of the model changed after it and
/// 	Inventor has no unsaved changes in the model. See <c>Docs/Tools.md</c>, "See a model in the viewer".
/// </remarks>
internal static partial class InventorTool
{
	/// <summary>
	/// 	The class ID of the SVF translator add-in of Inventor. It does not load at startup, so the export activates it.
	/// </summary>
	private const string SvfTranslatorId = "{C200B99B-B7DD-4114-A5E9-6557AB5ED8EC}";

	/// <summary>
	/// 	The largest file that <c>inventor_view_file</c> sends. A larger file is too large for one tool result.
	/// </summary>
	private const long MaxViewerFileBytes = 64L * 1024 * 1024;

	/// <summary>
	/// 	The errors that mean that no Inventor can export now. Only these let the export tool send an earlier export with
	/// 	no check of Inventor: on any other error Inventor runs, and the model can have unsaved changes.
	/// </summary>
	private static readonly HashSet<string> _noInventorErrors =
	[
		"inventor-not-running", "release-required", "instance-required", "addin-not-deployed", "inventor-starting-or-no-bridge"
	];

	/// <summary>
	/// 	The lines of a snippet that find the SVF translator, or stop with a message when this release has none.
	/// </summary>
	private const string FindSvfTranslator = $$"""
		TranslatorAddIn FindSvfTranslator()
		{
			try { return (TranslatorAddIn)Application.ApplicationAddIns.ItemById["{{SvfTranslatorId}}"]; }
			catch (Exception) { throw new InvalidOperationException("This Inventor release has no SVF translator. The viewer needs Inventor 2025 or later."); }
		}

		""";

	[McpServerTool(Name = ModelViewer.ViewTool, Title = "Show a model in the viewer", ReadOnly = true, OpenWorld = false)]
	[Description("""
		Shows a part or an assembly in a 3D viewer (the Autodesk Viewer) in a panel under this call, so the user can turn,
		zoom and inspect it. Nothing loads until the user clicks Load in the panel, because a large model takes time.
		Then the panel exports the model to SVF files in the server's folder and loads it. The model files stay on this
		computer; the panel loads only the viewer program from Autodesk.

		Inventor does not have to run when documentName is the full path of a saved file: the panel then has a button that
		starts a hidden Inventor for the export and closes it after. So call this tool first, and do not start Inventor for it.

		Changes no document. Needs Inventor 2025 or later. Only a client that shows MCP App panels lists this tool.
		Call it once for each model to show, and tell the user to click Load.
		""")]
	public static async Task<CallToolResult> ViewAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		InventorInstallations installations,
		[Description("A display name, a full path, or a full document name (the path with the model state) of an open part or assembly, or the full path of a file. Omit for the active document: during an edit in place, that is the document in edit.")] string? documentName = null,
		CancellationToken cancellationToken = default)
	{
		object result = await SafeAsync(async () => await RunJsonSnippetAsync(bridge, ToolDocument + FindSvfTranslator + """
			Document document = ToolDocument();
			string type = document.DocumentType switch
			{
				DocumentTypeEnum.kPartDocumentObject => "part",
				DocumentTypeEnum.kAssemblyDocumentObject => "assembly",
				_ => throw new ArgumentException($"inventor_view shows a part or an assembly. '{document.DisplayName}' is not one.")
			};
			_ = FindSvfTranslator();

			return System.Text.Json.JsonSerializer.Serialize(new
			{
				document = document.DisplayName,
				documentName = document.FullDocumentName,
				type,
				components = document is AssemblyDocument assembly ? assembly.ComponentDefinition.Occurrences.Count : (int?)null,
				referencedFiles = document.AllReferencedDocuments.Count,
				processId = System.Environment.ProcessId
			});
			""", cancellationToken, documentName).ConfigureAwait(false)).ConfigureAwait(false);

		string? error = ErrorCodeOf(result);

		// The bridge gives the same code for an Inventor that still loads, that has no add-in, or that this session did not
		// choose. The user can have the model open there with unsaved changes, so the model then gets the message of the bridge.
		if (error == BridgeErrorCodes.NotRunning
			&& installations.Running(releaseYear: null).All(static inventor => inventor.IsAutomation)
			&& FactsOfClosedModel(selection, installations, documentName) is { } closed)
		{
			return ViewerPanel(
				closed.Facts,
				closed.ReleaseYear,
				(closed.Facts.GetProperty("startsInventor").GetBoolean()
					? "Inventor is not running, and the panel under this call does not need it: its button Start Inventor and Load starts a hidden Inventor for the export and closes it after. " +
						"Nothing starts until the user clicks it. Tell the user to click that button. "
					: "Inventor is not running, and the panel under this call does not need it: the model did not change after an earlier export, so the panel loads that export and starts no Inventor. " +
						"Tell the user to click Load. ") +
				"Do not call inventor_start for this, and do not call the tool again for the same model.");
		}

		return result is JsonElement { ValueKind: JsonValueKind.Object } facts && error is null
			? ViewerPanel(
				facts,
				bridge.ReleaseYear,
				"The panel under this call shows the model after the user clicks Load. Nothing is exported until then. " +
				"Tell the user to click Load, and do not call the tool again for the same model. " +
				"Only when Inventor was started again after this call and the model did not load, call it again, so the user gets a panel that loads.")
			: new CallToolResult { Content = [Text(result)], IsError = true };
	}

	/// <summary>
	/// 	The error code of a result of <c>SafeAsync</c>, which gives a bridge failure as an object and a snippet result as
	/// 	JSON, so the code is read from the JSON that the client gets.
	/// </summary>
	private static string? ErrorCodeOf(object result) =>
		JsonSerializer.SerializeToElement(result, BridgeProtocol.SerializerOptions) is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("error", out JsonElement code)
			? code.GetString()
			: null;

	/// <summary>
	/// 	The result of <c>inventor_view</c> that shows the panel.
	/// </summary>
	private static CallToolResult ViewerPanel(JsonElement facts, int? releaseYear, string message) =>
		new()
		{
			Content =
			[
				new TextContentBlock
				{
					Text = JsonSerializer.Serialize(
						new
						{
							status = "waiting-for-user",
							facts,
							message
						},
						ToolPipeline.ResultSerializerOptions)
				}
			],
			Meta = ModelViewer.ResultMeta(facts, releaseYear)
		};

	[McpServerTool(Name = ModelViewer.ExportTool, Title = "Export a model for the viewer", ReadOnly = true, OpenWorld = false)]
	[Description("Only the viewer panel calls this tool, after the user clicks Load. A model must never call it.")]
	public static async Task<CallToolResult> ViewExportAsync(
		ViewerBridge viewerBridge,
		InventorInstallations installations,
		TimeProvider time,
		[Description("The full document name that inventor_view gave the panel.")] string documentName,
		[Description("The id of the Inventor process that inventor_view gave the panel.")] int? processId = null,
		[Description("The Inventor release that inventor_view gave the panel. Only for startInventor.")] int? release = null,
		[Description("True to start a hidden Inventor for this export and close it after, when the user clicked the button for it.")] bool startInventor = false,
		[Description("The id that inventor_view gave the panel.")] string? viewId = null,
		[Description("True when the host built the panel again: gives the earlier export only if the user loaded it in this panel, and never uses Inventor.")] bool reopen = false,
		CancellationToken cancellationToken = default)
	{
		ViewerExports.DeleteOld(time.GetUtcNow());

		if (reopen)
		{
			if (viewId is null || viewerBridge.WasLoaded(viewId) is false)
				return PanelFailure("not-loaded", "The user did not load the model in this panel.");

			return ViewerExports.FindUnchanged(documentName) is { } shown
				? ViewerReady(shown, exportMilliseconds: 0, reused: true)
				: PanelFailure("model-changed", "The model can have changed after the user loaded it. Click Load to show it again.");
		}

		CallToolResult result = await ExportForViewerAsync(viewerBridge, installations, documentName, processId, release, startInventor, cancellationToken).ConfigureAwait(false);

		if (viewId is not null && result.IsError is not true)
			viewerBridge.RememberLoaded(viewId);

		return result;
	}

	private static async Task<CallToolResult> ExportForViewerAsync(
		ViewerBridge viewerBridge,
		InventorInstallations installations,
		string documentName,
		int? processId,
		int? release,
		bool startInventor,
		CancellationToken cancellationToken)
	{
		string exportId = ViewerExports.ExportIdFor(documentName);
		string folder = ViewerExports.NewWorkFolder(exportId);
		ViewerModel? earlier = ViewerExports.FindUnchanged(documentName);

		// The snippet exports only when there is no earlier export of the unchanged files, or Inventor has unsaved changes
		// in the model, because Inventor exports from memory and the files on disk do not show those changes.
		// The Inventor of the viewer has no changes of the user. It marks a file of an older release as changed.
		string snippet = ToolDocument + FindSvfTranslator + $$"""
			Document document = ToolDocument();
			List<Document> modelDocuments = [document, .. document.AllReferencedDocuments.Cast<Document>()];

			bool unsaved = {{(startInventor ? "false" : "modelDocuments.Any(static item => item.Dirty)")}};

			if ({{(earlier is null ? "false" : "true")}} && unsaved is false)
				return System.Text.Json.JsonSerializer.Serialize(new { reuse = true });

			TranslatorAddIn translator = FindSvfTranslator();

			if (translator.Activated is false)
				translator.Activate();

			TranslationContext context = Application.TransientObjects.CreateTranslationContext();
			context.Type = IOMechanismEnum.kFileBrowseIOMechanism;
			NameValueMap options = Application.TransientObjects.CreateNameValueMap();
			_ = translator.get_HasSaveCopyAsOptions(document, context, options);
			options.Value["GeometryType"] = 1;
			options.Value["EnableExpressTranslation"] = false;
			options.Value["SVFFileOutputDir"] = {{CSharpLiteral.String(folder)}};
			options.Value["ExportFileProperties"] = true;
			options.Value["ObfuscateLabels"] = false;

			System.IO.Directory.CreateDirectory({{CSharpLiteral.String(folder)}});
			DataMedium medium = Application.TransientObjects.CreateDataMedium();
			medium.FileName = System.IO.Path.Combine({{CSharpLiteral.String(folder)}}, "model.collaboration");

			System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
			translator.SaveCopyAs(document, context, options, medium);

			return System.Text.Json.JsonSerializer.Serialize(new
			{
				exportMilliseconds = watch.ElapsedMilliseconds,
				unsaved,
				files = modelDocuments.Select(static item => item.FullFileName).Where(static file => file.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
			});
			""";

		object result = await SafeAsync(async () => startInventor
			? await RunInViewerInventorAsync(viewerBridge, ReleaseForViewer(installations, documentName, release), snippet, documentName, cancellationToken).ConfigureAwait(false)
			: await viewerBridge.RunAsync(processId, documentName, bridge => RunJsonSnippetAsync(bridge, snippet, cancellationToken, documentName), cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);

		string? error = ErrorCodeOf(result);

		if (result is not JsonElement { ValueKind: JsonValueKind.Object } export || error is not null)
		{
			ViewerExports.DeleteWorkFolder(folder);

			if (error is not null && _noInventorErrors.Contains(error) && earlier is not null)
				return ViewerReady(earlier, exportMilliseconds: 0, reused: true);

			return new CallToolResult { Content = [Text(result)], IsError = true };
		}

		if (earlier is not null && export.TryGetProperty("reuse", out _))
		{
			ViewerExports.DeleteWorkFolder(folder);

			return ViewerReady(earlier, exportMilliseconds: 0, reused: true);
		}

		ViewerModel? model;

		try
		{
			string[] files = export.TryGetProperty("files", out JsonElement list)
				? [.. list.EnumerateArray().Select(static item => item.GetString() ?? "")]
				: [];
			model = ViewerExports.Replace(exportId, folder, files, export.TryGetProperty("unsaved", out JsonElement unsaved) && unsaved.ValueKind is JsonValueKind.True);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return PanelFailure("export-in-use", "Another panel reads the earlier export of this model. Click Load again.");
		}

		if (model is null)
			return PanelFailure("export-not-found", "The SVF translator wrote no model. Inventor wrote nothing that the viewer can load.");

		return ViewerReady(model, export.TryGetProperty("exportMilliseconds", out JsonElement milliseconds) ? milliseconds.GetInt64() : 0, reused: false);
	}

	/// <summary>
	/// 	The result of the export tool: what the panel needs to load the model.
	/// </summary>
	/// <param name="model">
	/// 	The model of the export.
	/// </param>
	/// <param name="exportMilliseconds">
	/// 	The time of the export, or 0 for an earlier export.
	/// </param>
	/// <param name="reused">
	/// 	True when the model did not change after the earlier export, and the panel gets that export.
	/// </param>
	/// <returns>
	/// 	The result for the panel.
	/// </returns>
	private static CallToolResult ViewerReady(ViewerModel model, long exportMilliseconds, bool reused) => PanelText(new
	{
		exportId = model.ExportId,
		entry = model.Entry,
		files = model.Files.Count,
		bytes = model.Files.Sum(static file => file.Bytes),
		exportMilliseconds,
		exportedAt = model.ExportedAt,
		reused
	});

	[McpServerTool(Name = ModelViewer.FileTool, Title = "Send a file to the viewer", ReadOnly = true, OpenWorld = false)]
	[Description("Only the viewer panel calls this tool, for each file that the viewer reads. A model must never call it.")]
	public static async Task<CallToolResult> ViewFileAsync(
		[Description("The export ID that inventor_view_export gave the panel.")] string exportId,
		[Description("The path of the file, relative to the folder of the SVF file.")] string path,
		CancellationToken cancellationToken = default)
	{
		if (ViewerExports.FindModel(exportId) is not { } model)
			return PanelFailure("export-not-found", "The export does not exist. It is deleted one day after the export. Click Load again.");

		if (ViewerExports.ResolveFile(model, path) is not { } file)
			return PanelFailure("file-not-found", $"The export has no file '{path}' that the viewer can read.");

		try
		{
			if (new FileInfo(file).Length > MaxViewerFileBytes)
				return PanelFailure("file-too-large", $"'{path}' is larger than {MaxViewerFileBytes / (1024 * 1024)} MB.");

			byte[] bytes = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);

			return new CallToolResult { Content = [new TextContentBlock { Text = Convert.ToBase64String(bytes) }] };
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// A new export of the model can replace the folder while this call reads it.
			return PanelFailure("export-in-use", $"The file '{path}' is not readable now, because a new export of the model replaced it. Click Load again.");
		}
	}
}
