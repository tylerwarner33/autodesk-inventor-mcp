using System.Diagnostics;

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
	public async Task KeepAllLetsEachProcessStay()
	{
		using Process first = StartWaitingProcess();
		using Process second = StartWaitingProcess();

		try
		{
			HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
			Assert.True(jobs.Add(first));
			Assert.True(jobs.Add(second));

			jobs.KeepAll();
			jobs.Dispose();

			Assert.False(await ExitsWithinAsync(first, _stayWait));
			Assert.False(await ExitsWithinAsync(second, _stayWait));
		}
		finally
		{
			EndIfRunning(first);
			EndIfRunning(second);
		}
	}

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
