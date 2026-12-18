using ModelContextProtocol.Protocol;

using TylerWarner.InventorMcp.Server.Telemetry;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	The name, the title and the icons that the server sends to each client in the initialize response.
/// </summary>
/// <remarks>
/// 	A client shows the key of its own configuration entry in its server list, not this name.
/// 	The docs recommend the same text for the key. See <c>Docs/Connecting-Clients.md</c>.
/// 	The icons are <c>data:</c> URIs, because a client in a sandbox cannot load a remote image, and the server must work
/// 	offline.
/// </remarks>
internal static class ServerIdentity
{
	/// <summary>
	/// 	The name of the server.
	/// </summary>
	public const string Name = "tylerwarner-inventor-mcp";

	/// <summary>
	/// 	The name of the server that a person reads.
	/// </summary>
	public const string Title = "TylerWarner Inventor MCP";

	/// <summary>
	/// 	The page of the server.
	/// </summary>
	// The public page of the product that clients show, not a location that changes with the setup.
#pragma warning disable S1075
	public const string WebsiteUrl = "https://github.com/tylerwarner33/autodesk-inventor-mcp";
#pragma warning restore S1075

	private const string ResourcePrefix = "TylerWarner.InventorMcp.Server.Assets.";

	/// <summary>
	/// 	Makes the identity of the server, with the icons read from the embedded resources.
	/// </summary>
	/// <returns>
	/// 	The identity for <c>McpServerOptions.ServerInfo</c>.
	/// </returns>
	public static Implementation Create() => new()
	{
		Name = Name,
		Title = Title,
		Version = ServerTelemetry.Version,
		Description = "Drives a live Autodesk Inventor session, 2025 through 2027.",
		WebsiteUrl = WebsiteUrl,
		Icons =
		[
			ReadIcon("tw-logo.svg", "image/svg+xml", "any"),
			ReadIcon("tw-logo-64.png", "image/png", "64x64"),
			ReadIcon("tw-logo-256.png", "image/png", "256x256"),
		],
	};

	private static Icon ReadIcon(string fileName, string mimeType, string size)
	{
		using Stream stream = typeof(ServerIdentity).Assembly.GetManifestResourceStream(ResourcePrefix + fileName)
			?? throw new InvalidOperationException($"The embedded resource {fileName} is missing.");

		using MemoryStream bytes = new();
		stream.CopyTo(bytes);

		return new Icon
		{
			Source = $"data:{mimeType};base64,{Convert.ToBase64String(bytes.ToArray())}",
			MimeType = mimeType,
			Sizes = [size],
		};
	}
}
