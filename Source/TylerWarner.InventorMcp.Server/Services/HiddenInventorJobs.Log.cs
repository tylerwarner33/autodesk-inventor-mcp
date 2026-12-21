using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Services;

internal sealed partial class HiddenInventorJobs
{
	[LoggerMessage(Level = LogLevel.Warning, Message = "The hidden Inventor {ProcessId} is not in a job. It stays when the server is ended by force.")]
	private partial void LogAddFailed(int processId, Exception exception);

	[LoggerMessage(Level = LogLevel.Warning, Message = "The job of the hidden Inventor {ProcessId} could not change. 0 means each job.")]
	private partial void LogChangeFailed(int processId, Exception exception);
}
