using System.Text.Json;

using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	<c>inventor_dialog_click</c> clicks the button that the user chose, but never runs or trusts a flagged iLogic rule.
/// </summary>
[Trait("Level", "Unit")]
public sealed class DialogClickTests
{
	private const string Handle = "0x00001234";
	private const string AlertText = "iLogic has disabled a potentially harmful rule.";

	[Theory]
	[InlineData("Security Alert", "#32770", "Run the rule")]
	[InlineData("iLogic Security Advisor", "WindowsForms10.Window.8.app.0.1_r3_ad1", "OK")]
	public async Task ButtonThatAllowsARuleIsRefused(string title, string className, string button)
	{
		(JsonElement result, int clicks) = await ClickAsync(title, className, button);

		Assert.Equal("Refused", result.GetProperty("status").GetString());
		Assert.Contains("only the user can click it", result.GetProperty("message").GetString());
		Assert.Equal(0, clicks);
	}

	[Fact]
	public async Task ButtonThatDisablesTheRuleIsClicked()
	{
		(JsonElement result, int clicks) = await ClickAsync("Security Alert", "#32770", "Don't run the rule");

		Assert.Equal("Clicked", result.GetProperty("status").GetString());
		Assert.Equal(1, clicks);
	}

	private static async Task<(JsonElement Result, int Clicks)> ClickAsync(string title, string className, string button)
	{
		await using TestBridge bridge = new();
		_ = await bridge.StartCallAsync();
		bridge.Dialogs.Dialogs = [new DialogSnapshot(0x1234, title, className, null, AlertText, [new DialogButton(button, true, true)])];

		object result = await InventorTool.DialogClickAsync(bridge.Client, bridge.Dialogs, Handle, title, button, TestContext.Current.CancellationToken);

		return (JsonSerializer.SerializeToElement(result), bridge.Dialogs.ClickCalls);
	}
}
