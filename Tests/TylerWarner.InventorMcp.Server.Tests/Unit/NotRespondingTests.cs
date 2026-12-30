using System.Diagnostics;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using ModelContextProtocol.Protocol;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	A call that hangs while the client is connected: the message, the next call, and the end of Inventor by force.
/// </summary>
[Trait("Level", "Unit")]
public sealed class NotRespondingTests
{
	private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan _pastTheLimit = BridgeClient.NotRespondingAfter + (ProcessorIdleTime.SampleInterval * 2);

	[Fact]
	public async Task CallStopsItsWaitWhenInventorDoesNoWork()
	{
		await using TestBridge bridge = new(readProcessorTime: static _ => TimeSpan.Zero);
		(Task<string> call, TestConnection connection, _) = await bridge.StartCallAsync();

		await AdvanceAsync(bridge, call, BridgeClient.NotRespondingAfter - ProcessorIdleTime.SampleInterval);
		Assert.False(call.IsCompleted);

		await AdvanceAsync(bridge, call, ProcessorIdleTime.SampleInterval * 3);
		InventorBridgeException exception = await Assert.ThrowsAsync<InventorBridgeException>(() => call.WaitAsync(_limit, TestContext.Current.CancellationToken));

		Assert.Equal(BridgeErrorCodes.NotResponding, exception.Code);
		Assert.Equal(Environment.ProcessId, bridge.Client.NotRespondingProcessId);
		Assert.Empty(connection.Canceled);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task CallWaitsWhileInventorWorksOrCannotBeRead(bool canRead)
	{
		int reads = 0;
		await using TestBridge bridge = new(readProcessorTime: _ => canRead ? TimeSpan.FromSeconds(Interlocked.Increment(ref reads)) : null);
		(Task<string> call, TestConnection connection, TestRequest request) = await bridge.StartCallAsync();

		await AdvanceAsync(bridge, call, _pastTheLimit * 2);
		Assert.False(call.IsCompleted);

		await connection.RespondAsync(request.Id, "done");
		Assert.Equal("done", await call);
	}

	/// <summary>
	/// 	A call that waits in Inventor would run after the one that hangs, when nobody expects it.
	/// </summary>
	[Fact]
	public async Task NextCallIsSentOnlyAfterInventorAnsweredTheFirst()
	{
		await using TestBridge bridge = new(readProcessorTime: static _ => TimeSpan.Zero);
		(TestConnection connection, TestRequest first) = await HangAsync(bridge);

		InventorBridgeException refused = await Assert.ThrowsAsync<InventorBridgeException>(
			() => bridge.Client.InvokeAsync<string>(BridgeOperations.Session, null, TestContext.Current.CancellationToken));
		InventorBridgeException beforeTheQuestion = await Assert.ThrowsAsync<InventorBridgeException>(
			() => bridge.Client.RequireConnectionAsync(TestContext.Current.CancellationToken));

		Assert.Equal(BridgeErrorCodes.NotResponding, refused.Code);
		Assert.Equal(BridgeErrorCodes.NotResponding, beforeTheQuestion.Code);
		Assert.Equal(0, connection.QueuedRequests);

		await connection.RespondAsync(first.Id, "late");
		await TestBridge.WaitUntilAsync(() => bridge.Client.NotRespondingProcessId is null);

		(Task<string> next, _, TestRequest second) = await bridge.StartCallAsync(connection);
		await connection.RespondAsync(second.Id, "second");
		Assert.Equal("second", await next);
	}

	/// <summary>
	/// 	The client can leave after the message, and nobody can see a hidden Inventor that stays.
	/// </summary>
	/// <remarks>
	/// 	The cleanup itself makes the add-in work at its start, which must not look like an Inventor that works again.
	/// </remarks>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task CleanupMarksTheInventorThatStillDoesNotRespond(bool worksAgain)
	{
		TimeSpan used = TimeSpan.Zero;
		await using TestBridge bridge = new(readProcessorTime: static _ => TimeSpan.Zero, isAutomation: static _ => true);
		bridge.Selection.ChooseProcess(2025, Environment.ProcessId);
		_ = await HangAsync(bridge);

		StartedInventors started = new();
		started.Add(Environment.ProcessId);
		using HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

		// The cleanup closes the connection of the call that hangs, and opens a new one.
		Task<TestConnection> accept = bridge.Server.AcceptAsync();
		Task stop = new HiddenInventorCleanup(bridge.Client, bridge.Selection, started, jobs, bridge.Time, NullLogger<HiddenInventorCleanup>.Instance, _ => used).StopAsync(limit.Token);

		TestConnection connection = await accept;
		_ = await connection.ReadRequestAsync();
		used = TimeSpan.FromSeconds(2);
		bridge.Time.Advance(HiddenInventorCleanup.OwnWork);

		if (worksAgain)
			used += TimeSpan.FromSeconds(2);

		bridge.Time.Advance(HiddenInventorCleanup.OwnWork);
		await limit.CancelAsync();
		await stop;

		Assert.Equal(worksAgain is false, started.IsHung(Environment.ProcessId));
	}

	[Fact]
	public async Task HungHiddenInventorEndsByForce()
	{
		using Process process = StartHiddenProcess();

		try
		{
			string result = await EndAsync(process, isNotResponding: true, static _ => TimeSpan.Zero);

			Assert.Contains("ended", result, StringComparison.Ordinal);
			Assert.True(process.WaitForExit(_limit));
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	[Fact]
	public async Task QuestionIsAskedOneTimeForEachCallThatHangs()
	{
		await using TestBridge bridge = new(readProcessorTime: static _ => TimeSpan.Zero);
		Assert.False(bridge.Client.TryClaimNotRespondingQuestion());
		_ = await HangAsync(bridge);

		Assert.True(bridge.Client.TryClaimNotRespondingQuestion());
		Assert.False(bridge.Client.TryClaimNotRespondingQuestion());
	}

	/// <summary>
	/// 	Only the explicit choice ends Inventor, because its unsaved changes are lost.
	/// </summary>
	[Theory]
	[InlineData("accept", "end", true, "chose to end")]
	[InlineData("accept", "wait", false, "keep waiting")]
	[InlineData("accept", null, false, "keep waiting")]
	[InlineData("decline", "end", false, "keep waiting")]
	[InlineData("cancel", null, false, "the first error")]
	public async Task AnswerAtTheHangDecides(string action, string? choice, bool ends, string text)
	{
		int ended = 0;
		CallToolResult hung = new() { Content = [new TextContentBlock { Text = "the first error" }], IsError = true };
		ElicitResult answer = new()
		{
			Action = action,
			Content = choice is null ? null : new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [HungInventorQuestion.ChoiceField] = JsonSerializer.SerializeToElement(choice) }
		};

		CallToolResult result = await HungInventorQuestion.AnswerAsync(
			hung,
			processId: 1,
			() => Task.FromResult(answer),
			() =>
			{
				ended++;

				return Task.FromResult<object>(new { status = "ended" });
			});

		Assert.Equal(ends ? 1 : 0, ended);
		Assert.True(result.IsError);
		Assert.Contains(text, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
	}

	/// <summary>
	/// 	The user can take minutes to confirm, and Inventor can work again after that time.
	/// </summary>
	[Theory]
	[InlineData(false, false)]
	[InlineData(true, true)]
	public async Task InventorThatWorksAgainStays(bool isNotResponding, bool works)
	{
		using Process process = StartHiddenProcess();
		int reads = 0;

		try
		{
			string result = await EndAsync(process, isNotResponding, _ => works ? TimeSpan.FromSeconds(5 * Interlocked.Increment(ref reads)) : TimeSpan.Zero);

			Assert.Contains("inventor-works-again", result, StringComparison.Ordinal);
			Assert.False(process.HasExited);
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	[Fact]
	public async Task InventorThatWasNotStartedHiddenStays()
	{
		using Process process = StartHiddenProcess("rem");

		try
		{
			string result = await EndAsync(process, isNotResponding: true, static _ => TimeSpan.Zero);

			Assert.Contains("inventor-has-window", result, StringComparison.Ordinal);
			Assert.False(process.HasExited);
		}
		finally
		{
			EndIfRunning(process);
		}
	}

	private static async Task<(TestConnection Connection, TestRequest Request)> HangAsync(TestBridge bridge)
	{
		(Task<string> call, TestConnection connection, TestRequest request) = await bridge.StartCallAsync();
		await AdvanceAsync(bridge, call, _pastTheLimit);
		_ = await Assert.ThrowsAsync<InventorBridgeException>(() => call.WaitAsync(_limit, TestContext.Current.CancellationToken));

		return (connection, request);
	}

	/// <summary>
	/// 	Moves the fake time from check to check, and stops when the call ends.
	/// </summary>
	private static async Task AdvanceAsync(TestBridge bridge, Task call, TimeSpan total)
	{
		for (TimeSpan moved = TimeSpan.Zero; moved < total && call.IsCompleted is false; moved += BridgeClient.DialogCheckInterval)
		{
			int checks = bridge.Dialogs.DetectCalls;
			bridge.Time.Advance(BridgeClient.DialogCheckInterval);

			// The first check comes after two steps, because its wait is longer.
			if (moved > TimeSpan.Zero)
				await TestBridge.WaitUntilAsync(() => bridge.Dialogs.DetectCalls > checks || call.IsCompleted);

			await Task.Delay(15, TestContext.Current.CancellationToken);
		}
	}

	private static async Task<string> EndAsync(Process process, bool isNotResponding, Func<int, TimeSpan?> readProcessorTime)
	{
		FakeTimeProvider time = new();
		ReleaseSelection selection = new($"InventorMcp.Test.{Guid.NewGuid():N}", string.Empty);
		Task<object> end = InventorTool.EndNotRespondingAsync(() => isNotResponding, selection, time, process.Id, readProcessorTime, TestContext.Current.CancellationToken);
		time.Advance(ProcessorIdleTime.SampleInterval);

		return (await end.WaitAsync(_limit, TestContext.Current.CancellationToken)).ToString()!;
	}

	/// <summary>
	/// 	Starts a Windows program with no window that waits, with the switch of a hidden Inventor in its command line.
	/// </summary>
	private static Process StartHiddenProcess(string arguments = "rem " + AutomationProcess.HiddenArguments)
	{
		ProcessStartInfo startInfo = new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/k " + arguments)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardInput = true,
			RedirectStandardOutput = true
		};

		return Process.Start(startInfo) ?? throw new InvalidOperationException("cmd.exe did not start.");
	}

	private static void EndIfRunning(Process process)
	{
		if (process.HasExited is false)
			process.Kill();
	}
}
