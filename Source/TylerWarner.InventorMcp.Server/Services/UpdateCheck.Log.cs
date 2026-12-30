using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Services;

internal sealed partial class UpdateCheck
{
	[LoggerMessage(Level = LogLevel.Information, Message = "Update check. Newest version {Latest}, newest release {Stable}.")]
	private partial void LogChecked(PackageVersion? latest, PackageVersion? stable);

	[LoggerMessage(Level = LogLevel.Information, Message = "The update check did not work. The server tries again on another day.")]
	private partial void LogFailed(Exception exception);

	[LoggerMessage(Level = LogLevel.Information, Message = "The server could not use the state file of the update check. It tries again later.")]
	private partial void LogStateFailed(Exception exception);
}
