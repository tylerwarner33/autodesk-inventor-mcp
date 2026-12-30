using System.Diagnostics;

using TylerWarner.InventorMcp.Contracts.Models;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The job that ends a hidden Inventor with the server, with a small Windows program in place of Inventor.
/// </summary>
/// <remarks>
/// 	<see cref="HiddenInventorJobs.Dispose"/> closes the job handles, as Windows does when the server process ends by force.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class HiddenInventorJobsTests
{
	private static readonly TimeSpan _exitWait = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan _stayWait = TimeSpan.FromSeconds(1);

	[Fact]
	public async Task ProcessInAJobEndsWhenTheHandlesClose()
	{
		using Process process = StartWaitingProcess();

		try
		{
			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(process));

			jobs.Dispose();

			Assert.True(await ExitsWithinAsync(process, _exitWait));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	[Fact]
	public async Task ProcessStaysWhenItNoLongerEndsWithTheServer()
	{
		using Process process = StartWaitingProcess();

		try
		{
			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(process));
			Assert.True(jobs.SetEndWithServer(process.Id, endWithServer: false));

			jobs.Dispose();

			Assert.False(await ExitsWithinAsync(process, _stayWait));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	[Fact]
	public async Task ProcessThatAnotherProgramGotStaysWhenTheServerEnds()
	{
		using Process process = StartWaitingProcess();

		try
		{
			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(process));

			_ = InventorTool.GiveUpTaken(new ReleaseSelection($"InventorMcp.Test.{Guid.NewGuid():N}", string.Empty), new StartedInventors(), jobs, process.Id);
			jobs.Dispose();

			Assert.False(await ExitsWithinAsync(process, _stayWait));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	[Fact]
	public async Task ProcessEndsAgainWhenTheFlagIsSetAgain()
	{
		using Process process = StartWaitingProcess();

		try
		{
			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(process));
			Assert.True(jobs.SetEndWithServer(process.Id, endWithServer: false));
			Assert.True(jobs.SetEndWithServer(process.Id, endWithServer: true));

			jobs.Dispose();

			Assert.True(await ExitsWithinAsync(process, _exitWait));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	[Fact]
	public async Task KeepLetsOnlyTheGivenProcessStay()
	{
		using Process first = StartWaitingProcess();
		using Process second = StartWaitingProcess();

		try
		{
			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(first));
			Assert.True(jobs.Add(second));

			jobs.Keep([first.Id, int.MaxValue]);
			jobs.Dispose();

			Assert.True(await ExitsWithinAsync(second, _exitWait));
			Assert.False(await ExitsWithinAsync(first, _stayWait));
		}
		finally
		{
			EndIfRunning(first);
			EndIfRunning(second);
		}
	}

	/// <summary>
	/// 	A normal end of the server, with an Inventor that has no pipe yet.
	/// 	The shield stands for an Inventor whose add-in answered before.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task NormalEndKeepsOnlyAnInventorThatTheAddInAnsweredFor(bool answered)
	{
		using Process process = StartWaitingProcess();

		try
		{
			ReleaseSelection selection = new($"InventorMcp.Test.{Guid.NewGuid():N}", string.Empty);
			StartedInventors started = new();
			started.Add(process.Id);

			if (answered)
				started.MarkShielded(process.Id);

			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(process));

			await using TestBridge bridge = new();
			HiddenInventorCleanup cleanup = new(bridge.Client, selection, started, jobs, NoConfirmations(), TimeProvider.System, NullLogger<HiddenInventorCleanup>.Instance);
			await cleanup.StopAsync(TestContext.Current.CancellationToken);
			jobs.Dispose();

			Assert.Equal(answered is false, await ExitsWithinAsync(process, answered ? _stayWait : _exitWait));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	/// <summary>
	/// 	The end of the server after <see cref="HungCallWatch"/> marked the Inventor.
	/// 	The Inventor stays when it answers the cleanup, because it can show a window with unsaved changes.
	/// </summary>
	/// <remarks>
	/// 	The bridge accepts a pipe only from the process in its name, so the test process hosts it for the small program.
	/// </remarks>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task HungInventorEndsOnlyWhenItDoesNotAnswerTheCleanup(bool answers)
	{
		using Process process = StartWaitingProcess();

		try
		{
			StartedInventors started = new();
			started.Add(process.Id);
			started.MarkShielded(process.Id);
			started.MarkHung(process.Id);
			started.Add(Environment.ProcessId);

			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(process));

			await using TestPipeServer server = new();
			server.Listen();
			ReleaseSelection selection = new(server.Prefix, string.Empty, isAutomation: static _ => true);
			await using BridgeClient client = new(
				NullLogger<BridgeClient>.Instance,
				new FakeDialogs(),
				TimeProvider.System,
				selection,
				static () => DialogSettings.Defaults,
				static _ => null,
				static _ => [],
				static _ => true,
				static _ => true);

			using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
			Task<TestConnection> accept = server.AcceptAsync();
			Task stop = new HiddenInventorCleanup(client, selection, started, jobs, NoConfirmations(), TimeProvider.System, NullLogger<HiddenInventorCleanup>.Instance).StopAsync(limit.Token);
			TestConnection connection = await accept;
			TestRequest request = await connection.ReadRequestAsync();

			if (answers)
				await connection.RespondAsync(request.Id, new ExecutionResult(true, "{}", "System.String", [], [], null, null, 1));
			else
				await limit.CancelAsync();

			await stop;
			jobs.Dispose();

			Assert.Equal(answers is false, await ExitsWithinAsync(process, answers ? _stayWait : _exitWait));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	private static PendingConfirmations NoConfirmations() => new(Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", Guid.NewGuid().ToString("N")), TimeProvider.System);

	[Fact]
	public void ProcessThatNoJobHoldsIsNotChanged()
	{
		using Process process = StartWaitingProcess();
		using HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);

		try
		{
			Assert.False(jobs.SetEndWithServer(process.Id, endWithServer: false));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	[Fact]
	public void ProcessIdThatDoesNotRunIsNotChanged()
	{
		using HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);

		Assert.False(jobs.SetEndWithServer(int.MaxValue, endWithServer: false));
	}

	/// <summary>
	/// 	Starts a program that waits for some time and does nothing.
	/// </summary>
	private static Process StartWaitingProcess()
	{
		ProcessStartInfo startInfo = new(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 60 127.0.0.1")
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true
		};

		return Process.Start(startInfo) ?? throw new InvalidOperationException("ping.exe did not start.");
	}

	private static async Task<bool> ExitsWithinAsync(Process process, TimeSpan limit)
	{
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		timeout.CancelAfter(limit);

		try
		{
			await process.WaitForExitAsync(timeout.Token);

			return true;
		}
		catch (OperationCanceledException) when (TestContext.Current.CancellationToken.IsCancellationRequested is false)
		{
			return false;
		}
	}

	private static void EndIfRunning(Process process)
	{
		if (process.HasExited is false)
			process.Kill();
	}
}
