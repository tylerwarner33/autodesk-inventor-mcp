using System.Diagnostics;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The wait of inventor_start reports the Inventor that it started, also when another call moves the session.
/// </summary>
/// <remarks>
/// 	A <c>ping</c> process takes the place of the started Inventor. The test process hosts the pipe, so it takes the place
/// 	of the other Inventor.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class StartWaitTests
{
	private static readonly InventorRelease _release = new(2025, 29, "Inventor.exe", AddInDeployed: true);

	[Fact]
	public async Task SessionThatMovedToAnotherInventorIsNotReportedAsStarted()
	{
		await using TestBridge bridge = new();
		bridge.Server.Listen();
		_ = bridge.Server.AcceptAsync();
		using Process launched = StartLongProcess();

		try
		{
			// What inventor_use_release does while the start waits.
			JsonElement result = await WaitAsync(bridge, launched, () => bridge.Selection.ChooseProcess(2025, Environment.ProcessId));

			Assert.Equal("session-moved", result.GetProperty("status").GetString());
			Assert.Equal(launched.Id, result.GetProperty("processId").GetInt32());
			Assert.Equal(Environment.ProcessId, result.GetProperty("sessionProcessId").GetInt32());
			Assert.Contains($"processId {launched.Id}", result.GetProperty("message").GetString(), StringComparison.Ordinal);
			Assert.Equal(Environment.ProcessId, bridge.Selection.ChosenProcessId);
		}
		finally
		{
			launched.Kill();
		}
	}

	[Fact]
	public async Task DialogOfTheInventorThatTheSessionMovedToIsNotReportedAsTheStart()
	{
		const int Other = 4343;
		await using TestBridge bridge = new(running: [new RunningInventor(Other, null, null, HasMainWindow: true, ReleaseYear: 2025)]);
		bridge.Dialogs.Dialogs = [new(0x1234, "Log In", "WindowsForms10.Window.8.app.0.ffc8c_r3_ad1", "WinForm", "Vault:", [])];
		using Process launched = StartLongProcess();

		try
		{
			JsonElement result = await WaitAsync(bridge, launched, () => bridge.Selection.ChooseProcess(2025, Other));

			Assert.Equal("session-moved", result.GetProperty("status").GetString());
			Assert.Equal(launched.Id, result.GetProperty("processId").GetInt32());
		}
		finally
		{
			launched.Kill();
		}
	}

	/// <summary>
	/// 	The user can open an Inventor of the release while a start with a window waits.
	/// </summary>
	[Fact]
	public async Task BridgeOfAnotherInventorIsNotReportedAsTheStart()
	{
		await using TestBridge bridge = new();
		bridge.Server.Listen();
		_ = bridge.Server.AcceptAsync();
		using Process launched = StartLongProcess();

		try
		{
			JsonElement result = await WaitAsync(bridge, launched, static () => { }, newInstance: false);

			Assert.Equal("session-moved", result.GetProperty("status").GetString());
			Assert.Equal(launched.Id, result.GetProperty("processId").GetInt32());
			Assert.Equal(Environment.ProcessId, result.GetProperty("sessionProcessId").GetInt32());
		}
		finally
		{
			launched.Kill();
		}
	}

	[Fact]
	public async Task ProcessThatTookOverFromTheStartedOneIsFollowed()
	{
		await using TestBridge bridge = new();
		bridge.Server.Listen();
		_ = bridge.Server.AcceptAsync();
		using Process launched = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true, UseShellExecute = false })!;
		await launched.WaitForExitAsync(TestContext.Current.CancellationToken);

		JsonElement result = await WaitAsync(bridge, launched, static () => { },
			running: [new RunningInventor(Environment.ProcessId, null, null, HasMainWindow: true, ReleaseYear: 2025)]);

		Assert.Equal("started", result.GetProperty("status").GetString());
		Assert.Equal(Environment.ProcessId, result.GetProperty("processId").GetInt32());
	}

	/// <summary>
	/// 	An Inventor of a different start of this server does not hide the exit of this one.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ExitIsReportedWhenAnotherStartOfTheReleaseRuns(bool sessionMoves)
	{
		const int Other = 4343;
		await using TestBridge bridge = new();
		using Process launched = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true, UseShellExecute = false })!;
		await launched.WaitForExitAsync(TestContext.Current.CancellationToken);
		StartedInventors started = new(static _ => DateTime.UnixEpoch);
		started.Add(Other);

		JsonElement result = await WaitAsync(
			bridge,
			launched,
			() =>
			{
				if (sessionMoves)
					bridge.Selection.ChooseProcess(2025, Other);
			},
			running: [new RunningInventor(Other, null, null, HasMainWindow: true, ReleaseYear: 2025)],
			started: started);

		Assert.Equal("inventor-exited", result.GetProperty("error").GetString());
	}

	private static Process StartLongProcess() =>
		Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;

	/// <summary>
	/// 	Runs the wait from the choice that inventor_start makes for the launched process.
	/// </summary>
	private static async Task<JsonElement> WaitAsync(
		TestBridge bridge,
		Process launched,
		Action duringWait,
		bool newInstance = true,
		IReadOnlyList<RunningInventor>? running = null,
		StartedInventors? started = null)
	{
		if (newInstance)
			bridge.Selection.ChooseProcess(_release.Year, launched.Id);
		else
			bridge.Selection.Choose(_release.Year);

		InventorInstallations installations = new(NullLogger<InventorInstallations>.Instance, findRunning: _ => running ?? []);
		using HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);

		object result = await InventorTool.WaitForBridgeAsync(bridge.Client, bridge.Selection, installations, started ?? new StartedInventors(static _ => DateTime.UnixEpoch),
			jobs, _release, launched, newInstance ? [] : null, "window note", new OnProgress(duringWait), TestContext.Current.CancellationToken);

		return JsonSerializer.SerializeToElement(result);
	}

	private sealed class OnProgress(Action action) : IProgress<ProgressNotificationValue>
	{
		public void Report(ProgressNotificationValue value) => action();
	}
}
