using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Contracts.Models;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	What a hidden Inventor gets when the server ends, with and without a dialog that blocks it.
/// </summary>
[Trait("Level", "Unit")]
public sealed class HiddenInventorLeaveTests
{
	private const string QuitOrShow = "if (keep) inventor.Visible = true;";

	private static readonly ExecutionResult _done = new(true, "{}", "System.String", [], [], null, null, 1);

	private static readonly DialogSnapshot _securityAlert = new(
		0x1234,
		"Security Alert",
		"#32770",
		"Win32",
		"iLogic has disabled a potentially harmful rule.",
		[new DialogButton("Show details", true, true)]);

	[Fact]
	public async Task WithNoDialogItQuitsOrShows()
	{
		await using TestBridge bridge = new();
		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task leave = InventorTool.LeaveOrQuitAsync(bridge.Client, TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		TestRequest request = await connection.ReadRequestAsync();

		Assert.Contains(QuitOrShow, Code(request), StringComparison.Ordinal);

		await connection.RespondAsync(request.Id, _done);
		await leave;
	}

	/// <summary>
	/// 	The call that opened the dialog still waits in the add-in, and holds the queue of its connection.
	/// </summary>
	[Fact]
	public async Task WithADialogItShowsTheWindowOnANewConnection()
	{
		await using TestBridge bridge = new();
		(Task<string> opener, TestConnection first, _) = await bridge.StartCallAsync();
		bridge.Dialogs.Dialogs = [_securityAlert];
		await bridge.AdvanceAsync(BridgeClient.FirstDialogCheck);
		_ = await Assert.ThrowsAsync<InventorBridgeException>(() => opener);

		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task leave = InventorTool.LeaveOrQuitAsync(bridge.Client, TestContext.Current.CancellationToken);
		TestConnection second = await accept;
		TestRequest request = await second.ReadRequestAsync();

		string code = Code(request);
		Assert.Contains("inventor.Visible = true;", code, StringComparison.Ordinal);
		Assert.Contains("watch.Start();", code, StringComparison.Ordinal);
		Assert.DoesNotContain(QuitOrShow, code, StringComparison.Ordinal);
		Assert.Equal(0, first.QueuedRequests);
		Assert.Equal(0, bridge.Dialogs.ClickCalls);

		await second.RespondAsync(request.Id, _done);
		await leave;
	}

	[Fact]
	public async Task AFailureToShowTheWindowIsReported()
	{
		await using TestBridge bridge = new();
		bridge.Dialogs.Dialogs = [_securityAlert];

		// The first connection only finds the dialog. The second one shows the window.
		Task<TestConnection> accept = AcceptSecondAsync(bridge);
		Task leave = InventorTool.LeaveOrQuitAsync(bridge.Client, TestContext.Current.CancellationToken);
		TestConnection connection = await accept;
		TestRequest request = await connection.ReadRequestAsync();
		await connection.RespondAsync(request.Id, _done with { Succeeded = false, ReturnValue = null, ExceptionMessage = "no window" });

		InventorBridgeException failure = await Assert.ThrowsAsync<InventorBridgeException>(() => leave);
		Assert.Equal(BridgeErrorCodes.ExecutionFailed, failure.Code);
		Assert.Contains("no window", failure.Message, StringComparison.Ordinal);
	}

	private static async Task<TestConnection> AcceptSecondAsync(TestBridge bridge)
	{
		_ = await bridge.Server.AcceptAsync();

		return await bridge.Server.AcceptAsync();
	}

	private static string Code(TestRequest request) => request.Payload!.Value.GetProperty("code").GetString()!;
}
