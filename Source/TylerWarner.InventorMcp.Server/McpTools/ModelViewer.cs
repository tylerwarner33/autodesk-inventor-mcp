using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <summary>
/// 	The MCP App of the model viewer: the Autodesk Viewer v8 in a panel, with the model files from the server.
/// </summary>
/// <remarks>
/// 	The panel loads the viewer from the Autodesk CDN, and each model file through an app-only tool call, so the model
/// 	files never leave the computer and the server opens no port. See <c>Docs/Tools.md</c>, "See a model in the viewer",
/// 	and <c>.agents/rules/model-viewer.md</c>.
/// </remarks>
[McpServerResourceType]
internal static class ModelViewer
{
	/// <summary>
	/// 	The URI of the panel.
	/// </summary>
	// The ui:// URI names the resource for the host. It is not a location on a computer or on the internet.
#pragma warning disable S1075
	public const string ResourceUri = "ui://inventor-mcp/viewer.html";
#pragma warning restore S1075

	/// <summary>
	/// 	The tool that shows the panel. The model calls it.
	/// </summary>
	public const string ViewTool = "inventor_view";

	/// <summary>
	/// 	The tool that exports the model to SVF when the user clicks Load. Only the panel calls it.
	/// </summary>
	public const string ExportTool = "inventor_view_export";

	/// <summary>
	/// 	The tool that sends one file of an export. Only the panel calls it.
	/// </summary>
	public const string FileTool = "inventor_view_file";

	/// <summary>
	/// 	The key of the result <c>_meta</c> that holds the document to show.
	/// </summary>
	public const string ViewerKey = "inventormcp/viewer";

	/// <summary>
	/// 	The key of the result <c>_meta</c> that holds the Inventor release of the document.
	/// </summary>
	public const string ReleaseKey = "inventormcp/viewer-release";

	/// <summary>
	/// 	The key of the result <c>_meta</c> that holds the id of the panel. The host keeps the result, so a panel that it
	/// 	builds again has the same id.
	/// </summary>
	public const string ViewIdKey = "inventormcp/viewer-id";

	private const string ResourceName = "TylerWarner.InventorMcp.Server.Panels.Viewer.html";

	/// <summary>
	/// 	The hosts that the panel loads the viewer, its style sheet and its fonts from. The model files come from the
	/// 	server, so they need no host here.
	/// </summary>
	private static readonly List<string> _autodeskDomains =
	[
		"https://developer.api.autodesk.com",
		"https://cdn.derivative.autodesk.com",
		"https://fonts.autodesk.com"
	];

	private static readonly Lazy<string> _html = new(ReadHtml);

	/// <summary>
	/// 	Says if a tool is only for the viewer panel, so a model must not call it.
	/// </summary>
	public static bool IsAppOnly(string? tool) => tool is ExportTool or FileTool;

	/// <summary>
	/// 	Says if a tool works only in a client that shows panels, so a client with no panels does not list it.
	/// </summary>
	public static bool NeedsPanels(string? tool) => tool is ViewTool || IsAppOnly(tool);

	/// <summary>
	/// 	Gives a viewer tool the metadata of its panel.
	/// </summary>
	/// <param name="tool">
	/// 	A tool of the server.
	/// </param>
	/// <returns>
	/// 	True when the tool is a viewer tool, so it must get no other panel.
	/// </returns>
	public static bool SetToolUi(McpServerTool tool)
	{
		string name = tool.ProtocolTool.Name;

		if (NeedsPanels(name) is false)
			return false;

		_ = McpApps.SetAppUi(tool, new McpUiToolMeta
		{
			ResourceUri = ResourceUri,
			Visibility = IsAppOnly(name) ? [McpUiToolVisibility.App] : [McpUiToolVisibility.Model, McpUiToolVisibility.App]
		});

		return true;
	}

	/// <summary>
	/// 	The HTML of the panel.
	/// </summary>
	/// <returns>
	/// 	The resource, with a policy that lets the panel load only the viewer from the Autodesk CDN.
	/// </returns>
	[McpServerResource(UriTemplate = ResourceUri, Name = "TylerWarner Inventor MCP model viewer", MimeType = McpApps.HtmlMimeType)]
	[Description("The panel that shows a part or an assembly in the Autodesk Viewer, after the user clicks Load.")]
	public static TextResourceContents Read() => new()
	{
		Uri = ResourceUri,
		MimeType = McpApps.HtmlMimeType,
		Text = _html.Value,
		Meta = new JsonObject
		{
			["ui"] = JsonSerializer.SerializeToNode(
				new McpUiResourceMeta
				{
					PrefersBorder = true,
					Csp = new McpUiResourceCsp { ConnectDomains = [.. _autodeskDomains], ResourceDomains = [.. _autodeskDomains], FrameDomains = [] }
				},
				McpApps.SerializerOptions)
		}
	};

	/// <summary>
	/// 	The metadata of the result of <see cref="ViewTool"/>: the panel, and the document that the panel loads.
	/// </summary>
	/// <param name="document">
	/// 	The facts of the document, from the snippet of the tool.
	/// </param>
	/// <param name="releaseYear">
	/// 	The release that has the document open, for a Load after that Inventor closed.
	/// </param>
	/// <returns>
	/// 	The <c>_meta</c> of the result.
	/// </returns>
	public static JsonObject ResultMeta(JsonElement document, int? releaseYear) => new()
	{
		["ui"] = JsonSerializer.SerializeToNode(new McpUiToolMeta { ResourceUri = ResourceUri }, McpApps.SerializerOptions),
		[ViewerKey] = JsonSerializer.SerializeToNode(document),
		[ReleaseKey] = releaseYear,
		[ViewIdKey] = Guid.NewGuid().ToString("N")
	};

	private static string ReadHtml()
	{
		using Stream stream = typeof(ModelViewer).Assembly.GetManifestResourceStream(ResourceName)
			?? throw new InvalidOperationException("The embedded viewer is missing. The target BuildPanel builds it from Source/TylerWarner.InventorMcp.UI.");

		using StreamReader reader = new(stream);

		return reader.ReadToEnd();
	}
}
