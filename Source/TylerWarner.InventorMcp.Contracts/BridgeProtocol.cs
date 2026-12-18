using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TylerWarner.InventorMcp.Contracts;

/// <summary>
/// 	Constants shared by the MCP server and the Inventor add-in.
/// </summary>
public static class BridgeProtocol
{
	/// <summary>
	/// 	Name of the pipe that the add-in of one Inventor process listens on, ex. <c>TylerWarner.InventorMcp.Bridge.2026.12345</c>.
	/// </summary>
	/// <remarks>
	/// 	The name has the release and the process id, so the server learns the release from the pipe list before it
	/// 	connects, and a second Inventor of the same release has its own pipe. The pipe list is read with no connect.
	/// 	The handshake checks the bridge version. See <c>Docs/Architecture.md</c>, "A named pipe rather than a local HTTP port".
	/// </remarks>
	/// <param name="releaseYear">
	/// 	The release year, ex. 2026.
	/// </param>
	/// <param name="processId">
	/// 	The id of the Inventor process that hosts the add-in.
	/// </param>
	/// <param name="prefix">
	/// 	The start of the name. Only a test passes it.
	/// </param>
	/// <returns>
	/// 	The pipe name.
	/// </returns>
	public static string PipeNameFor(int releaseYear, int processId, string prefix = PipeNamePrefix) =>
		string.Create(CultureInfo.InvariantCulture, $"{prefix}.{releaseYear}.{processId}");

	/// <summary>
	/// 	Reads the release and the process id from the name of a bridge pipe.
	/// </summary>
	/// <param name="name">
	/// 	A name from the pipe list.
	/// </param>
	/// <param name="prefix">
	/// 	The start of the name, <see cref="PipeNamePrefix"/> unless a test uses another.
	/// </param>
	/// <param name="releaseYear">
	/// 	The release, or 0 when the name is not a bridge pipe.
	/// </param>
	/// <param name="processId">
	/// 	The process id, or 0 when the name is not a bridge pipe.
	/// </param>
	/// <returns>
	/// 	True when the name is <c>&lt;prefix&gt;.&lt;year&gt;.&lt;process id&gt;</c>.
	/// </returns>
	public static bool TryParsePipeName(string name, string prefix, out int releaseYear, out int processId)
	{
		releaseYear = 0;
		processId = 0;

		if (name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase) is false)
			return false;

		string[] parts = name[(prefix.Length + 1)..].Split('.');

		if (parts.Length == 2
			&& int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out releaseYear)
			&& int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out processId))
		{
			return true;
		}

		releaseYear = 0;
		processId = 0;

		return false;
	}

	/// <summary>
	/// 	The start of every bridge pipe name.
	/// </summary>
	public const string PipeNamePrefix = "TylerWarner.InventorMcp.Bridge";

	/// <summary>
	/// 	Bridge version. The add-in sends it as the version of its server info, and the server uses only a bridge of its
	/// 	own version.
	/// </summary>
	/// <remarks>
	/// 	Change it when a change to the bridge messages needs an add-in and a server of the same build. A new operation does
	/// 	not change it: an add-in without the operation answers <c>unknown-operation</c>.
	/// </remarks>
	public const int Version = 3;

	/// <summary>
	/// 	The MCP protocol version of the bridge. Both sides pin it, and accept no other.
	/// </summary>
	/// <remarks>
	/// 	Without the pin, the version follows the two SDK versions that meet, and an SDK update on one side changes the
	/// 	messages. An add-in of another MCP version fails the handshake, and the server reports it as outdated. Change it
	/// 	together with <see cref="Version"/>. See <c>Docs/Architecture.md</c>, "The bridge speaks MCP".
	/// </remarks>
	public const string McpVersion = "2026-07-28";

	/// <summary>
	/// 	Serializer options for the payloads and the results on both sides of the pipe.
	/// </summary>
	/// <remarks>
	/// 	The MCP transport writes one message for each line, so the writer must never indent.
	/// </remarks>
	public static readonly JsonSerializerOptions SerializerOptions = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		WriteIndented = false
	};
}
