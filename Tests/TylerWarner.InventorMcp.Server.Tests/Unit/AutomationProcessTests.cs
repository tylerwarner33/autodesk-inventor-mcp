using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	Which command line marks a process that a program started through COM.
/// </summary>
[Trait("Level", "Unit")]
public sealed class AutomationProcessTests
{
	[Theory]
	[InlineData("\"C:\\Program Files\\Autodesk\\Inventor 2025\\Bin\\Inventor.exe\" /Automation -Embedding")]
	[InlineData("Inventor.exe /Embedding")]
	[InlineData("Inventor.exe -EMBEDDING")]
	[InlineData("\"C:\\Program Files\\Autodesk\\Inventor 2025\\Bin\\Inventor.exe\" " + AutomationProcess.HiddenArguments)]
	public void AutomationSwitchMarksAutomation(string commandLine) =>
		Assert.True(AutomationProcess.HasAutomationSwitch(commandLine));

	[Theory]
	[InlineData("\"C:\\Program Files\\Autodesk\\Inventor 2025\\Bin\\Inventor.exe\"")]
	[InlineData("Inventor.exe /AutomationX")]
	[InlineData("Inventor.exe \"C:\\Embedding\\Part.ipt\"")]
	[InlineData("Inventor.exe -EmbeddingX")]
	[InlineData("")]
	public void OtherCommandLinesAreNotAutomation(string commandLine) =>
		Assert.False(AutomationProcess.HasAutomationSwitch(commandLine));

	[Fact]
	public void TestProcessIsNotAutomation() =>
		Assert.False(AutomationProcess.IsAutomation(Environment.ProcessId));

	[Fact]
	public void MissingProcessIsNotAutomation() =>
		Assert.False(AutomationProcess.IsAutomation(int.MaxValue - 1));
}
