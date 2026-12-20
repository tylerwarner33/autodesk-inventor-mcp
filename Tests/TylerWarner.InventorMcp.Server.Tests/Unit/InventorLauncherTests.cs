using System.ComponentModel;
using System.Diagnostics;

using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The start that <c>inventor_start</c> uses, with a small Windows program in place of Inventor.
/// </summary>
[Trait("Level", "Unit")]
public sealed class InventorLauncherTests
{
	private static readonly string _commandPrompt = Path.Combine(Environment.SystemDirectory, "cmd.exe");

	[Fact]
	public async Task StartedProcessGetsItsArgumentsAndGivesItsExitCode()
	{
		using Process process = InventorLauncher.Start(_commandPrompt, "/c exit 3");
		await process.WaitForExitAsync(TestContext.Current.CancellationToken);

		Assert.True(process.HasExited);
		Assert.Equal(3, process.ExitCode);
	}

	[Fact]
	public void MissingProgramThrows() =>
		Assert.Throws<Win32Exception>(() => InventorLauncher.Start(Path.Combine(Environment.SystemDirectory, "no-such-program.exe")));

	[Fact]
	public async Task EndedProcessDoesNotThrowWhenPowerThrottlingIsTurnedOff()
	{
		using Process process = InventorLauncher.Start(_commandPrompt, "/c exit");
		await process.WaitForExitAsync(TestContext.Current.CancellationToken);

		Assert.Null(Record.Exception(() => InventorLauncher.DisablePowerThrottling(process)));
	}
}
