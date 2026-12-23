using System.ComponentModel;
using System.Diagnostics;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The start that <c>inventor_start</c> uses, with a small Windows program in place of Inventor.
/// </summary>
[Trait("Level", "Unit")]
[Collection(HiddenStartCollection)]
public sealed class InventorLauncherTests
{
	/// <summary>
	/// 	The classes that start a process hidden, so they do not run at the same time.
	/// </summary>
	/// <remarks>
	/// 	A hidden start sets a variable of the whole test process for a moment. In the server, a gate lets one start run
	/// 	at a time.
	/// </remarks>
	internal const string HiddenStartCollection = "Hidden start";

	private static readonly string _commandPrompt = Path.Combine(Environment.SystemDirectory, "cmd.exe");

	[Fact]
	public async Task StartedProcessGetsItsArgumentsAndGivesItsExitCode()
	{
		using Process process = InventorLauncher.Start(_commandPrompt, "/c exit 3");
		await process.WaitForExitAsync(TestContext.Current.CancellationToken);

		Assert.True(process.HasExited);
		Assert.Equal(3, process.ExitCode);
	}

	[Theory]
	[InlineData(true, 1)]
	[InlineData(false, 0)]
	public async Task OnlyAHiddenStartTellsTheProgram(bool hidden, int expected)
	{
		string arguments = $"/c if defined {HiddenStart.Variable} (exit 1) else (exit 0)";

		using Process process = hidden ? InventorLauncher.StartHidden(_commandPrompt, arguments) : InventorLauncher.Start(_commandPrompt, arguments);
		await process.WaitForExitAsync(TestContext.Current.CancellationToken);

		Assert.Equal(expected, process.ExitCode);
		Assert.Null(Environment.GetEnvironmentVariable(HiddenStart.Variable));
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
