using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Contracts.Models;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	<c>suppressRules</c> on <c>inventor_eval_csharp</c> turns the iLogic rules back on, also after a dialog blocked the
/// 	snippet and the restore.
/// </summary>
[Trait("Level", "Unit")]
public sealed class RulesRestoreTests
{
	private readonly ApiReferenceService _apiReference = new(NullLogger<ApiReferenceService>.Instance);

	[Fact]
	public async Task ABlockedSnippetSaysThatTheRulesAreOffAndTheNextCallTurnsThemOn()
	{
		await using TestBridge bridge = new();
		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<object> call = InventorTool.EvaluateCSharpAsync(bridge.Client, _apiReference, "return 1;", suppressRules: true, cancellationToken: TestContext.Current.CancellationToken);
		TestConnection connection = await accept;

		TestRequest turnOff = await connection.ReadRequestAsync();
		await connection.RespondAsync(turnOff.Id, Succeeded("""{"previous":true}"""));
		TestRequest snippet = await connection.ReadRequestAsync();
		await connection.FailAsync(snippet.Id, BridgeErrorCodes.BlockedByDialog, "Inventor is blocked by a modal dialog.");
		TestRequest restore = await connection.ReadRequestAsync();
		await connection.FailAsync(restore.Id, BridgeErrorCodes.BlockedByDialog, "Inventor is blocked by a modal dialog.");

		string result = JsonSerializer.Serialize(await call);

		Assert.Contains(BridgeErrorCodes.BlockedByDialog, result, StringComparison.Ordinal);
		Assert.Contains("iLogic rules are still turned off", result, StringComparison.Ordinal);
		Assert.True(bridge.Client.OwesILogicRulesRestore);

		// The next call turns the rules on first, then sends its own request.
		Task<SessionInfo> next = bridge.Client.InvokeAsync<SessionInfo>(BridgeOperations.Session, null, TestContext.Current.CancellationToken);
		TestRequest owed = await connection.ReadRequestAsync();
		await connection.RespondAsync(owed.Id, Succeeded("""{"rulesEnabled":true}"""));
		TestRequest session = await connection.ReadRequestAsync();
		await connection.RespondAsync(session.Id, new SessionInfo("2025", 2025, Environment.ProcessId, ActiveDocument: null, OpenDocumentCount: 0, IsBusy: false));
		_ = await next;

		Assert.Equal(BridgeOperations.EvalCSharp, owed.Operation);
		Assert.Contains("automation.RulesEnabled = true;", owed.Payload!.Value.GetProperty("code").GetString(), StringComparison.Ordinal);
		Assert.Equal(BridgeOperations.Session, session.Operation);
		Assert.False(bridge.Client.OwesILogicRulesRestore);
	}

	[Fact]
	public async Task RulesThatWereOffBeforeTheCallNeedNoRestore()
	{
		await using TestBridge bridge = new();
		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<object> call = InventorTool.EvaluateCSharpAsync(bridge.Client, _apiReference, "return 1;", suppressRules: true, cancellationToken: TestContext.Current.CancellationToken);
		TestConnection connection = await accept;

		TestRequest turnOff = await connection.ReadRequestAsync();
		await connection.RespondAsync(turnOff.Id, Succeeded("""{"previous":false}"""));
		TestRequest snippet = await connection.ReadRequestAsync();
		await connection.FailAsync(snippet.Id, BridgeErrorCodes.BlockedByDialog, "Inventor is blocked by a modal dialog.");

		string result = JsonSerializer.Serialize(await call);

		Assert.DoesNotContain("still turned off", result, StringComparison.Ordinal);
		Assert.False(bridge.Client.OwesILogicRulesRestore);
		_ = await Assert.ThrowsAsync<TimeoutException>(() => connection.ReadRequestAsync(TimeSpan.FromMilliseconds(500)));
	}

	/// <summary>
	/// 	The process of the panel can make no other call, so the restore must not wait for one.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LateAnswerOfACallThatDidNotRespondTurnsTheRulesOn(bool fails)
	{
		await using TestBridge bridge = new(readProcessorTime: static _ => TimeSpan.Zero);
		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task<object> call = InventorTool.EvaluateCSharpAsync(bridge.Client, _apiReference, "return 1;", suppressRules: true, cancellationToken: TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		TestRequest turnOff = await connection.ReadRequestAsync();
		await connection.RespondAsync(turnOff.Id, Succeeded("""{"previous":true}"""));
		TestRequest snippet = await connection.ReadRequestAsync();

		await NotRespondingTests.AdvanceAsync(bridge, call, NotRespondingTests.PastTheLimit);
		Assert.Contains(BridgeErrorCodes.NotResponding, JsonSerializer.Serialize(await call), StringComparison.Ordinal);
		Assert.True(bridge.Client.OwesILogicRulesRestore);
		Assert.Equal(0, connection.QueuedRequests);

		if (fails)
			await connection.FailAsync(snippet.Id, BridgeErrorCodes.Internal, "The file did not open.");
		else
			await connection.RespondAsync(snippet.Id, Succeeded("1"));

		TestRequest restore = await connection.ReadRequestAsync();
		Assert.Contains("automation.RulesEnabled = true;", restore.Payload!.Value.GetProperty("code").GetString(), StringComparison.Ordinal);
		await connection.RespondAsync(restore.Id, Succeeded("""{"rulesEnabled":true}"""));
		await TestBridge.WaitUntilAsync(() => bridge.Client.OwesILogicRulesRestore is false);
	}

	private static ExecutionResult Succeeded(string json) => new(true, json, "String", [], [], null, null, 1);
}
