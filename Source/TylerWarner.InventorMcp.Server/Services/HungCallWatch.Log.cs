using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Services;

internal sealed partial class HungCallWatch
{
	[LoggerMessage(Level = LogLevel.Warning, Message = "The client is gone, and a tool call still runs. Inventor process {ProcessId} did no work for {Minutes} minutes, so the call is hung. The server ends.")]
	private partial void LogHung(double minutes, int? processId);
}
