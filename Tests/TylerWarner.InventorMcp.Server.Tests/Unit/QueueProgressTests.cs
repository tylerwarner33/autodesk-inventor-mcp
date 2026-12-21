using System.Collections.Concurrent;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The progress of a call that waits behind another bridge call.
/// </summary>
[Trait("Level", "Unit")]
public sealed class QueueProgressTests
{
	/// <summary>
	/// 	Starts a call in its own asynchronous flow, with its own progress, as the call tool filter does.
	/// </summary>
	private static async Task<string> CallAsync(TestBridge bridge, ConcurrentQueue<ProgressNotificationValue>? reports, CancellationToken cancellationToken)
	{
		CallProgress.Begin(reports is null
			? null
			: new CallProgress(
				(value, _) =>
				{
					reports.Enqueue(value);
					return Task.CompletedTask;
				},
				bridge.Time));

		return await bridge.Client.InvokeAsync<string>(BridgeOperations.Documents, null, cancellationToken);
	}

	[Fact]
	public async Task AWaitingCallNamesTheCallItWaitsForUntilItsTurn()
	{
		await using TestBridge bridge = new();
		(Task<string> slow, TestConnection connection, TestRequest request) = await bridge.StartCallAsync();
		ConcurrentQueue<ProgressNotificationValue> reports = [];
		Task<string> waiting = CallAsync(bridge, reports, TestContext.Current.CancellationToken);

		await bridge.AdvanceAsync(BridgeClient.FirstQueueReport - TimeSpan.FromMilliseconds(250));
		Assert.Empty(reports);

		await bridge.AdvanceAsync(TimeSpan.FromMilliseconds(250));
		await TestBridge.WaitUntilAsync(() => reports.Count == 1);
		await bridge.AdvanceAsync(BridgeClient.QueueReportInterval + TimeSpan.FromMilliseconds(250));
		await TestBridge.WaitUntilAsync(() => reports.Count == 2);

		ProgressNotificationValue[] sent = [.. reports];
		Assert.Equal("Waiting behind session, which has run for 2 s.", sent[0].Message);
		Assert.StartsWith("Waiting behind session, which has run for 7 s.", sent[1].Message, StringComparison.Ordinal);
		Assert.True(sent[1].Progress > sent[0].Progress);

		await connection.RespondAsync(request.Id, "slow");
		Assert.Equal("slow", await slow);
		TestRequest next = await connection.ReadRequestAsync();
		Assert.Equal(BridgeOperations.Documents, next.Operation);

		// The call has its turn now, so its own run reports nothing.
		await bridge.AdvanceAsync(BridgeClient.QueueReportInterval);
		Assert.Equal(2, reports.Count);

		await connection.RespondAsync(next.Id, "next");
		Assert.Equal("next", await waiting);
	}

	[Fact]
	public async Task ACallThatDoesNotWaitReportsNothing()
	{
		await using TestBridge bridge = new();
		ConcurrentQueue<ProgressNotificationValue> reports = [];
		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<string> call = CallAsync(bridge, reports, TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		TestRequest request = await connection.ReadRequestAsync();

		await bridge.AdvanceAsync(BridgeClient.FirstQueueReport + TimeSpan.FromSeconds(1));
		await connection.RespondAsync(request.Id, "done");

		Assert.Equal("done", await call);
		Assert.Empty(reports);
	}

	[Fact]
	public async Task ReportingCallsKeepTheirOrder()
	{
		await using TestBridge bridge = new();
		(Task<string> slow, TestConnection connection, TestRequest request) = await bridge.StartCallAsync();
		ConcurrentQueue<ProgressNotificationValue> reports = [];

		// The second call reports, and the third one does not. A wait in steps would put the second one behind the third.
		Task<string> second = CallAsync(bridge, reports, TestContext.Current.CancellationToken);
		Task<string> third = bridge.Client.InvokeAsync<string>(BridgeOperations.Parameters, null, TestContext.Current.CancellationToken);
		await bridge.AdvanceAsync(BridgeClient.FirstQueueReport + TimeSpan.FromMilliseconds(250));
		await TestBridge.WaitUntilAsync(() => reports.IsEmpty is false);

		await connection.RespondAsync(request.Id, "1");
		Assert.Equal("1", await slow);
		TestRequest next = await connection.ReadRequestAsync();
		Assert.Equal(BridgeOperations.Documents, next.Operation);
		await connection.RespondAsync(next.Id, "2");
		Assert.Equal("2", await second);
		TestRequest last = await connection.ReadRequestAsync();
		await connection.RespondAsync(last.Id, "3");
		Assert.Equal("3", await third);
	}

	[Fact]
	public async Task ACancelEndsTheWaitAndTheReports()
	{
		await using TestBridge bridge = new();
		(Task<string> slow, TestConnection connection, TestRequest request) = await bridge.StartCallAsync();
		ConcurrentQueue<ProgressNotificationValue> reports = [];
		using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<string> waiting = CallAsync(bridge, reports, cancel.Token);
		await bridge.AdvanceAsync(BridgeClient.FirstQueueReport + TimeSpan.FromMilliseconds(250));
		await TestBridge.WaitUntilAsync(() => reports.Count == 1);

		await cancel.CancelAsync();
		_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
		await bridge.AdvanceAsync(BridgeClient.QueueReportInterval + TimeSpan.FromMilliseconds(250));
		_ = Assert.Single(reports);

		// The canceled wait must not keep the gate.
		await connection.RespondAsync(request.Id, "slow");
		Assert.Equal("slow", await slow);
		(Task<string> after, _, TestRequest afterRequest) = await bridge.StartCallAsync(connection);
		await connection.RespondAsync(afterRequest.Id, "after");
		Assert.Equal("after", await after);
	}

	[Fact]
	public async Task AProgressThatCannotBeSentDoesNotFailTheCall()
	{
		CallProgress progress = new(static (_, _) => throw new IOException("The client closed."), TimeProvider.System);

		Assert.False(await progress.ReportAsync("Waiting.", TestContext.Current.CancellationToken));
	}
}
