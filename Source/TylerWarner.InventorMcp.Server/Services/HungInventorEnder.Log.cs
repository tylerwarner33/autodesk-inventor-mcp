using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Services;

internal sealed partial class HungInventorEnder
{
	[LoggerMessage(Level = LogLevel.Information, Message = "The user clicked End Inventor in the panel, for the Inventor process {ProcessId}.")]
	private partial void LogRequest(int processId);

	[LoggerMessage(Level = LogLevel.Information, Message = "The end of the Inventor process {ProcessId}: {Result}")]
	private partial void LogResult(int processId, string result);
}
