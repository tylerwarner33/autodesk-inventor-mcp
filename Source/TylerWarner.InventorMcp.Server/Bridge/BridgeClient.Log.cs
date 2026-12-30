using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Bridge;

// The source generator writes these methods, so a log call costs nothing when its level is off.
internal sealed partial class BridgeClient
{
	[LoggerMessage(Level = LogLevel.Warning, Message = "The bridge connection dropped: {Cause}. Reconnecting once.")]
	private partial void LogConnectionDropped(Exception exception, string cause);

	[LoggerMessage(Level = LogLevel.Warning, Message = "The bridge pipe {PipeName} accepted no connection. Cause: {Code}.")]
	private partial void LogConnectTimedOut(string pipeName, string code);

	[LoggerMessage(Level = LogLevel.Warning, Message = "The bridge on pipe {PipeName} did not complete the MCP handshake. Cause: {Code}.")]
	private partial void LogHandshakeFailed(Exception exception, string pipeName, string code);

	[LoggerMessage(Level = LogLevel.Warning, Message = "The bridge on pipe {PipeName} is of bridge version {AddInVersion}, not {ServerVersion}. Cause: {Code}.")]
	private partial void LogVersionMismatch(string pipeName, string? addInVersion, int serverVersion, string code);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Inventor {ProcessId} is blocked, but no dialog of its process was found.")]
	private partial void LogBlockedWithoutDialog(int processId);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Inventor {ProcessId} did not answer a call, and did no work for {Minutes} minutes.")]
	private partial void LogNotResponding(int processId, double minutes);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Dialog settings: {Problem}")]
	private partial void LogDialogSettingsProblem(string problem);

	[LoggerMessage(
		Level = LogLevel.Warning,
		Message = "A dialog blocks Inventor {ProcessId}: '{Title}' ({Framework}, {Type}, class {ClassName}). Buttons: {Buttons}. " +
			"Action: {Action}. {ReadError}Text: {Text}")]
	private partial void LogBlockingDialog(
		int processId,
		string title,
		string framework,
		string type,
		string className,
		string buttons,
		string action,
		string readError,
		string text);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Could not write the dialog click to the audit log.")]
	private partial void LogAuditWriteFailed(Exception exception);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Refused the bridge pipe {PipeName}: {Refusal}")]
	private partial void LogPipeRefused(string pipeName, string refusal);

	[LoggerMessage(Level = LogLevel.Information, Message = "Connected to the Inventor bridge on pipe {PipeName}, hosted by process {ProcessId}.")]
	private partial void LogConnected(string pipeName, int? processId);

	[LoggerMessage(Level = LogLevel.Information, Message = "Turned the iLogic rules back on in Inventor {ProcessId}, after a call that could not.")]
	private partial void LogILogicRulesRestored(int processId);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Did not turn the iLogic rules back on: the bridge now goes to Inventor {ProcessId}, not {OwedProcessId}.")]
	private partial void LogILogicRulesRestoreDropped(int? processId, int owedProcessId);
}
