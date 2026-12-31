using System.Globalization;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Contracts.Models;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	Which hidden Inventor a session closes when it moves to another one, and what it tells when that one stays open.
/// </summary>
[Trait("Level", "Unit")]
public sealed class PreviousInventorTests
{
	private const int InUse = 100;
	private const int Hidden = 200;
	private const int WithWindow = 300;
	private const int OfAnotherSession = 400;
	private const int StillLoads = 500;

	private static readonly DateTime _startTime = new(2026, 12, 31, 6, 0, 0, DateTimeKind.Local);
	private static readonly DateTime _quitDeadline = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void OnlyAHiddenInventorThatThisServerStartedAndDoesNotUseIsPrevious()
	{
		StartedInventors started = Started(InUse, Hidden, WithWindow);

		Assert.Equal([Hidden], InventorTool.PreviousInventors(Selection(), started, InUse).Select(static instance => instance.ProcessId));
		Assert.Equal([InUse], InventorTool.PreviousInventors(Selection(), started, Hidden).Select(static instance => instance.ProcessId));
	}

	/// <summary>
	/// 	The steps for unsaved changes use keepPrevious, so it must not keep the Inventor in use open after a later switch.
	/// </summary>
	[Fact]
	public async Task KeepPreviousAppliesToOneSwitchOnly()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		// TestBridge disposes the client.
		PreviousInventorBridge previous = new(other.Client, other.Selection);
		StartedInventors started = Started(InUse, Hidden);
		object result = new { status = "started" };

		Assert.Same(result, await InventorTool.ClosePreviousAsync(result, session.Client, Selection(), started, previous, keepPrevious: true, TestContext.Current.CancellationToken));
		Assert.Equal([InUse], InventorTool.PreviousInventors(Selection(), started, Hidden).Select(static instance => instance.ProcessId));
		Assert.Equal([Hidden], InventorTool.PreviousInventors(Selection(), started, InUse).Select(static instance => instance.ProcessId));
	}

	/// <summary>
	/// 	No user can see it, so the result must name it although it cannot close now.
	/// </summary>
	[Fact]
	public void AnInventorThatStillLoadsIsFoundUntilItIsToldToQuit()
	{
		StartedInventors started = Started(InUse, Hidden, StillLoads);

		Assert.Equal([StillLoads], InventorTool.PreviousWithoutBridge(Selection(), started, InUse));

		started.MarkClosing(StillLoads);
		Assert.Empty(InventorTool.PreviousWithoutBridge(Selection(), started, InUse));

		// A new process with the same id was not told to quit.
		started.Add(StillLoads);
		_ = Assert.Single(InventorTool.PreviousWithoutBridge(Selection(), started, InUse));
	}

	[Fact]
	public async Task ASwitchReportsAnInventorThatStillLoads()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		await ConnectAsync(session);

		JsonElement result = JsonSerializer.SerializeToElement(await SwitchAsync(session, other, new { status = "started" }));

		JsonElement reported = Assert.Single(result.GetProperty("previousInventors").EnumerateArray());
		Assert.Equal(StillLoads, reported.GetProperty("processId").GetInt32());
		Assert.Equal("no-bridge", reported.GetProperty("status").GetString());
	}

	[Fact]
	public async Task AStartThatFailsClosesNothing()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		await ConnectAsync(session);
		object result = new { error = "inventor-exited" };

		Assert.Same(result, await SwitchAsync(session, other, result));
	}

	/// <summary>
	/// 	The result tells how to use the new Inventor, so the same call must not close it.
	/// </summary>
	[Fact]
	public async Task AStartWhoseSessionMovedDoesNotCloseItsOwnInventor()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		await ConnectAsync(session);
		object result = new { status = "session-moved", processId = Hidden, message = "To use it, call inventor_use_release." };

		Assert.Same(result, await SwitchAsync(session, other, result, Started(Hidden, StillLoads)));
	}

	/// <summary>
	/// 	The call that moved the session can close the new Inventor before the start returns.
	/// </summary>
	[Fact]
	public async Task AStartWhoseInventorWasToldToQuitDoesNotOfferIt()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		await ConnectAsync(session);
		StartedInventors started = Started(Hidden);
		started.MarkClosing(Hidden);
		object moved = new { status = "session-moved", processId = Hidden, message = "To use it, call inventor_use_release." };

		JsonElement result = JsonSerializer.SerializeToElement(await SwitchAsync(session, other, moved, started));

		Assert.Equal("session-moved", result.GetProperty("status").GetString());
		Assert.Contains("Do not use it", result.GetProperty("message").GetString(), StringComparison.Ordinal);
		Assert.False(result.TryGetProperty("previousInventors", out _));
	}

	/// <summary>
	/// 	When another program takes the new Inventor, the choice is cleared, and the connection to that Inventor stays open.
	/// </summary>
	[Fact]
	public async Task NothingClosesWhenTheConnectionIsNotToTheChoice()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		await ConnectAsync(session);
		session.Selection.Choose(null);
		object result = new { status = "started" };

		Assert.True(session.Client.IsConnected);
		Assert.Same(result, await SwitchAsync(session, other, result));
	}

	/// <summary>
	/// 	The start can fail, or the new Inventor can still load, so the session has nothing to move to.
	/// </summary>
	[Fact]
	public async Task NothingClosesWhenTheSessionReachesNoInventor()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		// TestBridge disposes the client.
		PreviousInventorBridge previous = new(other.Client, other.Selection);
		object result = new { status = "still-starting" };

		Assert.Same(result, await InventorTool.ClosePreviousAsync(result, session.Client, Selection(), Started(Hidden), previous, keepPrevious: false, TestContext.Current.CancellationToken));
	}

	[Theory]
	[InlineData("""{"state":"unsaved-changes","dirty":["Grid.ipt"]}""", "unsaved-changes", "Grid.ipt")]
	[InlineData("""{"state":"in-view","dirty":[]}""", "in-view", "Its window is in view")]
	[InlineData("""{"state":"too-late","dirty":[]}""", "not-closed", "ignores this request later")]
	[InlineData("{}", "not-closed", "could not be read")]
	public async Task AnInventorThatStaysOpenIsReported(string answer, string status, string text)
	{
		await using TestBridge bridge = new();
		// TestBridge disposes the client.
		PreviousInventorBridge previous = new(bridge.Client, bridge.Selection);
		StartedInventors started = Started(Environment.ProcessId);
		PipeInstance inventor = new(bridge.Server.PipeName, 2025, Environment.ProcessId, IsAutomation: true);

		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<object> close = InventorTool.CloseOnePreviousAsync(previous, started, inventor, _quitDeadline, TestContext.Current.CancellationToken, TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		TestRequest request = await connection.ReadRequestAsync();
		Assert.Contains("if (state == \"closed\") Application.Quit();", request.Payload!.Value.GetProperty("code").GetString(), StringComparison.Ordinal);
		await connection.RespondAsync(request.Id, new ExecutionResult(true, answer, "System.String", [], [], null, null, 1));

		JsonElement result = JsonSerializer.SerializeToElement(await close);
		Assert.Equal(status, result.GetProperty("status").GetString());
		Assert.Contains(text, result.GetRawText(), StringComparison.Ordinal);
		Assert.False(bridge.Client.IsConnected);
		Assert.False(started.IsClosing(Environment.ProcessId));
	}

	/// <summary>
	/// 	The add-in can unload before it answers the quit, and the process ends some seconds later.
	/// </summary>
	[Fact]
	public async Task ALostAnswerToTheQuitIsNotReportedAsOpen()
	{
		await using TestBridge bridge = new();
		// TestBridge disposes the client.
		PreviousInventorBridge previous = new(bridge.Client, bridge.Selection);
		StartedInventors started = Started(Environment.ProcessId);
		PipeInstance inventor = new(bridge.Server.PipeName, 2025, Environment.ProcessId, IsAutomation: true);
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<object> close = InventorTool.CloseOnePreviousAsync(previous, started, inventor, _quitDeadline, limit.Token, TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		_ = await connection.ReadRequestAsync();
		connection.Disconnect();
		await connection.DisposeAsync();

		// The process of the test stands for the Inventor, so it does not end.
		await TestBridge.WaitUntilAsync(() => started.IsClosing(Environment.ProcessId));
		await limit.CancelAsync();

		Assert.Equal("still-closing", JsonSerializer.SerializeToElement(await close).GetProperty("status").GetString());
	}

	/// <summary>
	/// 	A busy Inventor runs the quit after the wait ended. The result says that it stays open, so it must not quit then.
	/// </summary>
	[Fact]
	public async Task AnInventorThatDoesNotAnswerInTimeGetsADeadlineForTheQuit()
	{
		await using TestBridge bridge = new();
		// TestBridge disposes the client.
		PreviousInventorBridge previous = new(bridge.Client, bridge.Selection);
		StartedInventors started = Started(Environment.ProcessId);
		PipeInstance inventor = new(bridge.Server.PipeName, 2025, Environment.ProcessId, IsAutomation: true);
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<object> close = InventorTool.CloseOnePreviousAsync(previous, started, inventor, _quitDeadline, limit.Token, TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		TestRequest request = await connection.ReadRequestAsync();
		string code = request.Payload!.Value.GetProperty("code").GetString()!;
		await limit.CancelAsync();

		string check = $"UtcNow.Ticks > {_quitDeadline.Ticks.ToString(CultureInfo.InvariantCulture)}L) state = \"too-late\";";
		Assert.Contains(check, code, StringComparison.Ordinal);
		Assert.True(code.IndexOf(check, StringComparison.Ordinal) < code.IndexOf("Application.Quit();", StringComparison.Ordinal));
		Assert.Equal("not-closed", JsonSerializer.SerializeToElement(await close).GetProperty("status").GetString());
		Assert.False(started.IsClosing(Environment.ProcessId));
	}

	/// <summary>
	/// 	Connects the client to the test pipe, so the session has an Inventor in use.
	/// </summary>
	private static async Task ConnectAsync(TestBridge session)
	{
		(Task<string> call, TestConnection connection, TestRequest request) = await session.StartCallAsync();
		await connection.RespondAsync(request.Id, "connected");
		_ = await call;
	}

	/// <summary>
	/// 	Runs the close after a switch, by default with one started Inventor that still loads.
	/// </summary>
	private static Task<object> SwitchAsync(TestBridge session, TestBridge other, object result, StartedInventors? started = null) =>
		// TestBridge disposes the client.
		InventorTool.ClosePreviousAsync(result, session.Client, Selection(), started ?? Started(StillLoads), new PreviousInventorBridge(other.Client, other.Selection), keepPrevious: false, TestContext.Current.CancellationToken);

	private static StartedInventors Started(params int[] processIds)
	{
		StartedInventors started = new(static _ => _startTime);

		foreach (int processId in processIds)
			started.Add(processId);

		return started;
	}

	private static ReleaseSelection Selection() => new(
		"InventorMcp.Test.Previous",
		environmentValue: string.Empty,
		listPipes: static () => [.. new[] { InUse, Hidden, WithWindow, OfAnotherSession }.Select(static processId => BridgeProtocol.PipeNameFor(2025, processId, "InventorMcp.Test.Previous"))],
		inSession: static _ => true,
		isAutomation: static processId => processId != WithWindow,
		isAddInDeployed: static _ => true);
}
