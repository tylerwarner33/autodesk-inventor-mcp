using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Ends a hidden Inventor that this server started, after the user clicked End Inventor in the panel of a call that hangs.
/// </summary>
/// <remarks>
/// 	Claude Desktop runs the calls of a panel in a second server process, which does not own the Inventor. The click must
/// 	not depend on the model: it can refuse a message of a panel, because that is not text of the user.
/// 	<c>inventor_stop</c> does the work, so its checks apply here too.
/// 	See <c>Docs/Architecture.md</c>, "A call that hangs does not wait for all time".
/// </remarks>
/// <param name="confirmations">
/// 	Gives the requests of the panel.
/// </param>
/// <param name="end">
/// 	Ends the Inventor process, and gives the result for the user.
/// </param>
/// <param name="timeProvider">
/// 	The clock.
/// </param>
/// <param name="logger">
/// 	The log of the server.
/// </param>
internal sealed partial class HungInventorEnder(
	PendingConfirmations confirmations,
	Func<int, CancellationToken, Task<object>> end,
	TimeProvider timeProvider,
	ILogger<HungInventorEnder> logger) : BackgroundService
{
	/// <summary>
	/// 	The time between two looks for a request.
	/// </summary>
	public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

	private readonly ILogger<HungInventorEnder> _logger = logger;

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		using PeriodicTimer timer = new(CheckInterval, timeProvider);

		while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
		{
			if (confirmations.TakeEndRequest() is not { } request)
				continue;

			LogRequest(request.ProcessId);
			object result;

			try
			{
				result = await end(request.ProcessId, stoppingToken).ConfigureAwait(false);
			}
			catch (Exception exception) when (exception is InventorBridgeException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
			{
				result = new { error = "not-ended", message = $"Inventor was not ended. {exception.Message}" };
			}

			string json = JsonSerializer.Serialize(result, ToolPipeline.ResultSerializerOptions);
			LogResult(request.ProcessId, json);
			confirmations.RecordEndResult(request.Token, json);
		}
	}
}
