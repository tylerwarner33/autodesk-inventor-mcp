using ModelContextProtocol;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Sends the progress of one tool call to the client.
/// </summary>
/// <remarks>
/// 	The call tool filter sets it when the request has a progress token, and the bridge call below the tool reads it.
/// 	The same pattern as <see cref="DialogReports"/>.
/// 	The progress value is the time since the start of the call, because MCP needs a value that only increases and a
/// 	tool can report on the same token (ex. <c>inventor_session</c>).
/// </remarks>
/// <param name="send">
/// 	Sends one notification.
/// </param>
/// <param name="timeProvider">
/// 	The clock of the progress value.
/// </param>
internal sealed class CallProgress(Func<ProgressNotificationValue, CancellationToken, Task> send, TimeProvider timeProvider)
{
	private static readonly AsyncLocal<CallProgress?> _current = new();

	private readonly long _started = timeProvider.GetTimestamp();

	/// <summary>
	/// 	The progress of the current tool call, or null when its client asked for none.
	/// </summary>
	public static CallProgress? Current => _current.Value;

	/// <summary>
	/// 	Sets the progress of the current tool call.
	/// </summary>
	/// <param name="progress">
	/// 	The progress, or null when the request has no token.
	/// </param>
	public static void Begin(CallProgress? progress) => _current.Value = progress;

	/// <summary>
	/// 	Sends a message. Never throws, because a caller can own a place in a queue that an exception would leak.
	/// </summary>
	/// <param name="message">
	/// 	Operation names and times only, never a payload, a file name or a document name.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the send.
	/// </param>
	/// <returns>
	/// 	False when the message could not be sent.
	/// </returns>
	public async Task<bool> ReportAsync(string message, CancellationToken cancellationToken)
	{
		try
		{
			await send(
				new ProgressNotificationValue { Progress = (float)timeProvider.GetElapsedTime(_started).TotalSeconds, Message = message },
				cancellationToken).ConfigureAwait(false);

			return true;
		}
		catch (Exception)
		{
			// Progress is optional. The call itself meets a canceled token or a closed client.
			return false;
		}
	}
}
