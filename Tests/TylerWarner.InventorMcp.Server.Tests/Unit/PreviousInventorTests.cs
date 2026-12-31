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

	private static readonly DateTime _startTime = new(2026, 12, 31, 6, 0, 0, DateTimeKind.Local);

	[Fact]
	public void OnlyAHiddenInventorThatThisServerStartedAndDoesNotUseIsPrevious()
	{
		StartedInventors started = Started(InUse, Hidden, WithWindow);

		Assert.Equal([Hidden], InventorTool.PreviousInventors(Selection(), started, InUse).Select(static instance => instance.ProcessId));
		Assert.Equal([InUse], InventorTool.PreviousInventors(Selection(), started, Hidden).Select(static instance => instance.ProcessId));
	}

	[Fact]
	public void AnInventorThatTheUserWantsToKeepIsNotPrevious()
	{
		StartedInventors started = Started(InUse, Hidden);
		started.Keep(Hidden);

		Assert.Empty(InventorTool.PreviousInventors(Selection(), started, InUse));

		// A new process with the same id is not the one that the user wanted to keep.
		started.Add(Hidden);
		_ = Assert.Single(InventorTool.PreviousInventors(Selection(), started, InUse));
	}

	[Fact]
	public async Task KeepPreviousKeepsEachStartedInventorAndDoesNotChangeTheResult()
	{
		await using TestBridge session = new();
		await using TestBridge other = new();
		// TestBridge disposes the client.
		PreviousInventorBridge previous = new(other.Client, other.Selection);
		StartedInventors started = Started(InUse, Hidden);
		object result = new { status = "started" };

		Assert.Same(result, await InventorTool.ClosePreviousAsync(result, session.Client, Selection(), started, previous, keepPrevious: true, TestContext.Current.CancellationToken));
		Assert.True(started.IsKept(InUse));
		Assert.True(started.IsKept(Hidden));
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
	[InlineData("{}", "not-closed", "could not be read")]
	public async Task AnInventorThatStaysOpenIsReported(string answer, string status, string text)
	{
		await using TestBridge bridge = new();
		// TestBridge disposes the client.
		PreviousInventorBridge previous = new(bridge.Client, bridge.Selection);
		PipeInstance inventor = new(bridge.Server.PipeName, 2025, Environment.ProcessId, IsAutomation: true);

		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<object> close = InventorTool.CloseOnePreviousAsync(previous, inventor, TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		TestRequest request = await connection.ReadRequestAsync();
		Assert.Contains("if (state == \"closed\") Application.Quit();", request.Payload!.Value.GetProperty("code").GetString(), StringComparison.Ordinal);
		await connection.RespondAsync(request.Id, new ExecutionResult(true, answer, "System.String", [], [], null, null, 1));

		JsonElement result = JsonSerializer.SerializeToElement(await close);
		Assert.Equal(status, result.GetProperty("status").GetString());
		Assert.Contains(text, result.GetRawText(), StringComparison.Ordinal);
		Assert.False(bridge.Client.IsConnected);
	}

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
