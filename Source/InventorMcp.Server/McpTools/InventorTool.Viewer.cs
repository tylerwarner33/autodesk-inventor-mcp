using System.ComponentModel;
using System.Text.Json;

using InventorMcp.Server.Bridge;
using InventorMcp.Server.Services;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InventorMcp.Server.McpTools;

/// <remarks>
/// 	The model viewer. <c>inventor_view</c> shows the panel with the document and a Load button, and changes nothing.
/// 	When the user clicks Load, the panel calls <c>inventor_view_export</c>, which exports the document to SVF with the
/// 	SVF translator of Inventor (2025 and later), then calls <c>inventor_view_file</c> for each file that the viewer reads.
/// 	The export writes only to the server's own folder, which deletes itself, like <c>Results</c>, so the three tools are
/// 	read-only. See <c>Docs/Tools.md</c>, "See a model in the viewer".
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

		Changes no document. Needs Inventor 2025 or later. Only a client that shows MCP App panels lists this tool.
		Call it once for each model to show, and tell the user to click Load.
		""")]
	public static async Task<CallToolResult> ViewAsync(
		BridgeClient bridge,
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
				referencedFiles = document.AllReferencedDocuments.Count
			});
			""", cancellationToken, documentName).ConfigureAwait(false)).ConfigureAwait(false);

		if (result is not JsonElement { ValueKind: JsonValueKind.Object } facts || facts.TryGetProperty("error", out _))
			return new CallToolResult { Content = [Text(result)], IsError = true };

		return new CallToolResult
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
							message = "The panel under this call shows the model after the user clicks Load. Nothing is exported until then. " +
								"Tell the user to click Load, and do not call the tool again for the same model."
						},
						ToolPipeline.ResultSerializerOptions)
				}
			],
			Meta = ModelViewer.ResultMeta(facts)
		};
	}

	[McpServerTool(Name = ModelViewer.ExportTool, Title = "Export a model for the viewer", ReadOnly = true, OpenWorld = false)]
	[Description("Only the viewer panel calls this tool, after the user clicks Load. A model must never call it.")]
	public static async Task<CallToolResult> ViewExportAsync(
		BridgeClient bridge,
		TimeProvider time,
		[Description("The full document name that inventor_view gave the panel.")] string documentName,
		CancellationToken cancellationToken = default)
	{
		ViewerExports.DeleteOld(time.GetUtcNow());
		(string exportId, string folder) = ViewerExports.NewExport();

		object result = await SafeAsync(async () => await RunJsonSnippetAsync(bridge, ToolDocument + FindSvfTranslator + $$"""
			Document document = ToolDocument();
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

			return System.Text.Json.JsonSerializer.Serialize(new { document = document.DisplayName, exportMilliseconds = watch.ElapsedMilliseconds });
			""", cancellationToken, documentName).ConfigureAwait(false)).ConfigureAwait(false);

		if (result is not JsonElement { ValueKind: JsonValueKind.Object } export || export.TryGetProperty("error", out _))
			return new CallToolResult { Content = [Text(result)], IsError = true };

		if (ViewerExports.FindModel(exportId) is not { } model)
			return PanelFailure("export-not-found", "The SVF translator wrote no model. Inventor wrote nothing that the viewer can load.");

		return PanelText(new
		{
			exportId,
			entry = model.Entry,
			files = model.Files.Count,
			bytes = model.Files.Sum(static file => file.Bytes),
			exportMilliseconds = export.TryGetProperty("exportMilliseconds", out JsonElement milliseconds) ? milliseconds.GetInt64() : 0
		});
	}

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

		if (new FileInfo(file).Length > MaxViewerFileBytes)
			return PanelFailure("file-too-large", $"'{path}' is larger than {MaxViewerFileBytes / (1024 * 1024)} MB.");

		byte[] bytes = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);

		return new CallToolResult { Content = [new TextContentBlock { Text = Convert.ToBase64String(bytes) }] };
	}
}
