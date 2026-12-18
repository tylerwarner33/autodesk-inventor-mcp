using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	Which release a session talks to, with fake pipes that carry release names.
/// </summary>
[Trait("Level", "Unit")]
public sealed class ReleaseSelectionTests
{
	private const string Prefix = "InventorMcp.Test.Selection";

	private static ReleaseSelection Selection(string environmentValue = "", params string[] pipes) =>
		new(Prefix, environmentValue, () => pipes, static _ => true, static instance => $"process {instance.ProcessId} (started test)", static _ => false, static _ => true);

	// The processes in automation are started through COM by a program.
	private static ReleaseSelection SelectionWithAutomation(int[] automation, params string[] pipes) =>
		new(Prefix, string.Empty, () => pipes, static _ => true, static instance => $"process {instance.ProcessId} (started test)", automation.Contains);

	private static string Pipe(int year, int processId = 100) => BridgeProtocol.PipeNameFor(year, processId, Prefix);

	// The test process hosts the fake pipes, so the host check accepts it.
	private static BridgeClient ClientFor(ReleaseSelection selection) =>
		new(NullLogger<BridgeClient>.Instance, new FakeDialogs(), new FakeTimeProvider(), selection, checkHost: static _ => null);

	[Fact]
	public void NoChoiceAndOnePipeUsesThatPipe()
	{
		PipeResolution resolution = Selection(pipes: Pipe(2026)).Resolve();

		Assert.Equal(Pipe(2026), resolution.PipeName);
		Assert.Equal(2026, resolution.ReleaseYear);
	}

	[Fact]
	public void AutomationProcessAloneIsNotUsedUnasked()
	{
		ReleaseSelection selection = SelectionWithAutomation([100], Pipe(2025, 100));

		PipeResolution resolution = selection.Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.NotRunning, resolution.ErrorCode);
		Assert.Contains("through COM", resolution.Message);
		Assert.Contains("inventor_use_release", resolution.Message);
		Assert.Empty(selection.RunningReleases());
	}

	[Fact]
	public void UserProcessWinsOverAnAutomationProcessOfTheSameRelease()
	{
		PipeResolution resolution = SelectionWithAutomation([100], Pipe(2025, 100), Pipe(2025, 200)).Resolve();

		Assert.Equal(Pipe(2025, 200), resolution.PipeName);
		Assert.Equal(200, resolution.ProcessId);
	}

	[Fact]
	public void AutomationProcessOfAnotherReleaseDoesNotRequireAReleaseChoice()
	{
		ReleaseSelection selection = SelectionWithAutomation([100], Pipe(2025, 100), Pipe(2027, 200));

		PipeResolution resolution = selection.Resolve();

		Assert.Equal(Pipe(2027, 200), resolution.PipeName);
		Assert.Equal([2027], selection.RunningReleases());
	}

	[Fact]
	public void ChosenAutomationProcessIsUsed()
	{
		ReleaseSelection selection = SelectionWithAutomation([100], Pipe(2025, 100), Pipe(2025, 200));

		selection.ChooseProcess(2025, 100);

		Assert.Equal(Pipe(2025, 100), selection.Resolve().PipeName);
	}

	[Fact]
	public void LockedAutomationProcessStaysInUse()
	{
		PipeResolution resolution = SelectionWithAutomation([100], Pipe(2025, 100), Pipe(2025, 200)).Resolve(lockedProcessId: 100);

		Assert.Equal(Pipe(2025, 100), resolution.PipeName);
	}

	[Fact]
	public void RunningInstancesMarksTheAutomationProcess()
	{
		IReadOnlyList<PipeInstance> instances = SelectionWithAutomation([100], Pipe(2025, 100), Pipe(2025, 200)).RunningInstances();

		Assert.True(instances.Single(instance => instance.ProcessId == 100).IsAutomation);
		Assert.False(instances.Single(instance => instance.ProcessId == 200).IsAutomation);
	}

	[Fact]
	public void NoChoiceAndTwoPipesRequiresAChoice()
	{
		PipeResolution resolution = Selection(string.Empty, Pipe(2025), Pipe(2027)).Resolve();

		Assert.Equal(BridgeErrorCodes.ReleaseRequired, resolution.ErrorCode);
		Assert.Contains("2025", resolution.Message);
		Assert.Contains("2027", resolution.Message);
	}

	[Fact]
	public void EnvironmentVariableWinsOverAnotherPipe()
	{
		PipeResolution resolution = Selection("2027", Pipe(2025), Pipe(2027)).Resolve();

		Assert.Equal(Pipe(2027), resolution.PipeName);
	}

	[Fact]
	public void ToolChoiceWinsOverTheEnvironmentVariable()
	{
		ReleaseSelection selection = Selection("2027");

		selection.Choose(2025);

		Assert.Equal(2025, selection.Chosen);
		Assert.Equal("chosen", selection.Source);

		selection.Choose(null);

		Assert.Equal(2027, selection.Chosen);
		Assert.Equal("environment", selection.Source);
	}

	[Fact]
	public void ChosenReleaseNeverFallsBackToAnotherPipe()
	{
		ReleaseSelection selection = Selection(pipes: Pipe(2025));

		selection.Choose(2026);

		PipeResolution resolution = selection.Resolve();

		// The pipe of release 2025 is not offered for release 2026, and no message is set, so the client examines the machine.
		Assert.Null(resolution.PipeName);
		Assert.Equal(2026, resolution.ReleaseYear);
		Assert.Equal(BridgeErrorCodes.NotRunning, resolution.ErrorCode);
		Assert.Null(resolution.Message);
	}

	[Fact]
	public void TwoProcessesOfOneReleaseRequireAChoice()
	{
		PipeResolution resolution = Selection(string.Empty, Pipe(2026, 111), Pipe(2026, 222)).Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.InstanceRequired, resolution.ErrorCode);
		Assert.Contains("111", resolution.Message, StringComparison.Ordinal);
		Assert.Contains("222", resolution.Message, StringComparison.Ordinal);
		Assert.Contains("inventor_use_release", resolution.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ChosenProcessIsUsedAndIsTheOnlyOneUsed()
	{
		ReleaseSelection selection = Selection(string.Empty, Pipe(2026, 111), Pipe(2026, 222));

		selection.ChooseProcess(2026, 222);
		PipeResolution resolution = selection.Resolve();

		Assert.Equal(Pipe(2026, 222), resolution.PipeName);
		Assert.Equal(222, resolution.ProcessId);
		Assert.Equal(2026, selection.Chosen);
		Assert.Equal(222, selection.ChosenProcessId);
	}

	[Fact]
	public void ChosenProcessThatIsGoneIsNotRunningAndDoesNotFallBackToAnotherProcess()
	{
		// Only the process 111 runs. The chosen process 222 closed.
		ReleaseSelection selection = new(Prefix, string.Empty, () => [Pipe(2026, 111)], static processId => processId == 111, static instance => $"process {instance.ProcessId} (started test)");

		selection.ChooseProcess(2026, 222);
		PipeResolution resolution = selection.Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.NotRunning, resolution.ErrorCode);
		Assert.Contains("222", resolution.Message, StringComparison.Ordinal);
		Assert.Contains("has closed", resolution.Message, StringComparison.Ordinal);
		// The message lists the process that is left, so the model can choose it with no other call.
		Assert.Contains("Inventor 2026 process 111", resolution.Message, StringComparison.Ordinal);
		Assert.Contains("inventor_use_release", resolution.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("loading", resolution.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ChosenProcessThatRunsWithNoPipeIsStillLoading()
	{
		// The chosen process 222 runs, and its add-in has not opened the pipe yet.
		ReleaseSelection selection = Selection(string.Empty, Pipe(2026, 111));

		selection.ChooseProcess(2026, 222);
		PipeResolution resolution = selection.Resolve();

		Assert.Equal(BridgeErrorCodes.NotRunning, resolution.ErrorCode);
		Assert.Contains("waitSeconds", resolution.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("has closed", resolution.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ChosenProcessThatIsGoneWithNoOtherBridgeOffersAStart()
	{
		ReleaseSelection selection = new(Prefix, string.Empty, static () => [], static _ => false, static instance => $"process {instance.ProcessId} (started test)");

		selection.ChooseProcess(2026, 222);
		PipeResolution resolution = selection.Resolve();

		Assert.Contains("No other Inventor hosts the MCP bridge", resolution.Message, StringComparison.Ordinal);
		Assert.Contains("inventor_start", resolution.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void TheRetryOfARequestDoesNotMoveToAnotherProcess()
	{
		ReleaseSelection selection = Selection(string.Empty, Pipe(2026, 222));

		// The session used the process 111. Only 222 hosts a bridge now.
		PipeResolution moved = selection.Resolve(lockedProcessId: 111, retry: true);

		Assert.Equal(BridgeErrorCodes.InstanceRequired, moved.ErrorCode);
		Assert.Contains("111", moved.Message, StringComparison.Ordinal);
		Assert.Contains("process 222 (started test)", moved.Message, StringComparison.Ordinal);
		Assert.Equal(Pipe(2026, 222), selection.Resolve(lockedProcessId: 222, retry: true).PipeName);
	}

	[Fact]
	public void ANewCallAfterARestartUsesTheOnlyProcessThatIsLeft()
	{
		// The user restarted Inventor: the process 111 is gone, and the new process is 222.
		ReleaseSelection selection = Selection(string.Empty, Pipe(2026, 222));

		selection.Choose(2026);
		PipeResolution resolution = selection.Resolve(lockedProcessId: 111);

		Assert.Equal(Pipe(2026, 222), resolution.PipeName);
		Assert.Equal(222, resolution.ProcessId);
	}

	[Fact]
	public void ANewCallStaysOnItsProcessAndAsksWhenItIsGoneAndTwoAreLeft()
	{
		ReleaseSelection selection = Selection(string.Empty, Pipe(2026, 111), Pipe(2026, 222), Pipe(2026, 333));

		Assert.Equal(Pipe(2026, 222), selection.Resolve(lockedProcessId: 222).PipeName);

		PipeResolution gone = selection.Resolve(lockedProcessId: 444);

		Assert.Equal(BridgeErrorCodes.InstanceRequired, gone.ErrorCode);
		Assert.Contains("444", gone.Message, StringComparison.Ordinal);
		Assert.Contains("process 333 (started test)", gone.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void AProcessIsDescribedByItsStartTimeAndItsId()
	{
		string description = ReleaseSelection.DescribeProcess(new PipeInstance("pipe", 2026, Environment.ProcessId));

		Assert.StartsWith($"process {Environment.ProcessId} (started ", description, StringComparison.Ordinal);
		Assert.Equal("process -1", ReleaseSelection.DescribeProcess(new PipeInstance("pipe", 2026, -1)));
	}

	[Fact]
	public void ASessionWithItsProcessGoneAndNoOtherProcessIsNotRunning()
	{
		ReleaseSelection selection = Selection();

		selection.Choose(2026);

		Assert.Equal(BridgeErrorCodes.NotRunning, selection.Resolve(lockedProcessId: 111).ErrorCode);
	}

	[Fact]
	public void AProcessOfAnotherWindowsSessionIsNotListed()
	{
		ReleaseSelection selection = new(Prefix, string.Empty, () => [Pipe(2026, 111), Pipe(2026, 222)], static processId => processId == 222);

		Assert.Equal([222], selection.RunningInstances().Select(static instance => instance.ProcessId));
		Assert.Equal(Pipe(2026, 222), selection.Resolve().PipeName);
	}

	[Fact]
	public void APipeOfProtocolTwoIsOutdated()
	{
		PipeResolution resolution = Selection(pipes: $"{Prefix}.2026").Resolve();

		Assert.Equal(BridgeErrorCodes.BridgeOutdated, resolution.ErrorCode);
		Assert.Contains("redeploy", resolution.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void APipeOfProtocolTwoForAnotherReleaseDoesNotHideTheChosenRelease()
	{
		ReleaseSelection selection = Selection(pipes: $"{Prefix}.2025");

		selection.Choose(2026);

		Assert.Equal(BridgeErrorCodes.NotRunning, selection.Resolve().ErrorCode);
	}

	[Fact]
	public void ABridgeOfANewerProtocolAsksForAClientRestart()
	{
		PipeResolution resolution = Selection(pipes: $"{Prefix}.v{BridgeProtocol.Version + 1}.2026.111").Resolve();

		Assert.Equal(BridgeErrorCodes.VersionMismatch, resolution.ErrorCode);
		Assert.Contains("restart the MCP client", resolution.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ABridgeOfThisProtocolWinsOverAnOutdatedPipe() =>
		Assert.Equal(Pipe(2026), Selection(string.Empty, $"{Prefix}.2025", Pipe(2026)).Resolve().PipeName);

	[Fact]
	public void ChoosingAProcessChangesTheGenerationAndChoosingAReleaseClearsIt()
	{
		ReleaseSelection selection = Selection();

		selection.ChooseProcess(2026, 111);
		selection.ChooseProcess(2026, 111);

		Assert.Equal(1, selection.Generation);

		selection.Choose(2026);

		Assert.Null(selection.ChosenProcessId);
		Assert.Equal(2, selection.Generation);
	}

	[Fact]
	public void EnvironmentValueThatIsNotAReleaseIsReported()
	{
		PipeResolution resolution = Selection("2019", Pipe(2025)).Resolve();

		Assert.Equal(BridgeErrorCodes.ReleaseRequired, resolution.ErrorCode);
		Assert.Contains("2019", resolution.Message);
	}

	[Fact]
	public void OnlyTheLegacyPipeIsOutdated() =>
		Assert.Equal(BridgeErrorCodes.BridgeOutdated, Selection(pipes: Prefix).Resolve().ErrorCode);

	[Fact]
	public void NoPipeIsNotRunning() => Assert.Equal(BridgeErrorCodes.NotRunning, Selection().Resolve().ErrorCode);

	[Fact]
	public void GenerationChangesOnlyWhenTheReleaseChanges()
	{
		ReleaseSelection selection = Selection();

		selection.Choose(2025);
		selection.Choose(2025);

		Assert.Equal(1, selection.Generation);

		selection.Choose(null);

		Assert.Equal(2, selection.Generation);
	}

	[Fact]
	public async Task SystemPipesAreListedByRelease()
	{
		await using TestPipeServer older = new(2025);
		await using TestPipeServer newer = new(2027, older.Prefix);
		older.Listen();
		newer.Listen();

		ReleaseSelection selection = new(older.Prefix, string.Empty);

		Assert.Equal([2025, 2027], selection.RunningReleases());
		Assert.Equal(BridgeErrorCodes.ReleaseRequired, selection.Resolve().ErrorCode);
	}

	[Fact]
	public async Task LegacyPipeOnTheSystemIsOutdated()
	{
		await using TestPipeServer legacy = new(null);
		legacy.Listen();

		Assert.Equal(BridgeErrorCodes.BridgeOutdated, new ReleaseSelection(legacy.Prefix, string.Empty).Resolve().ErrorCode);
	}

	[Fact]
	public async Task NoChoiceAndOnePipeConnectsToIt()
	{
		await using TestPipeServer server = new(2026);
		server.Listen();
		await using BridgeClient client = ClientFor(new ReleaseSelection(server.Prefix, string.Empty));

		Task<TestConnection> accept = server.AcceptAsync();

		Assert.True(await client.TryConnectAsync(TestContext.Current.CancellationToken));
		_ = await accept;

		Assert.Equal(2026, client.ReleaseYear);
	}

	[Fact]
	public async Task NoChoiceAndTwoPipesFailsWithReleaseRequired()
	{
		await using TestPipeServer older = new(2025);
		await using TestPipeServer newer = new(2027, older.Prefix);
		older.Listen();
		newer.Listen();
		await using BridgeClient client = ClientFor(new ReleaseSelection(older.Prefix, string.Empty));

		InventorBridgeException exception = await Assert.ThrowsAsync<InventorBridgeException>(
			() => client.InvokeAsync<string>(BridgeOperations.Ping, null, TestContext.Current.CancellationToken));

		Assert.Equal(BridgeErrorCodes.ReleaseRequired, exception.Code);
	}

	[Fact]
	public async Task EnvironmentVariableConnectsToThatReleaseWhenAnotherPipeExists()
	{
		await using TestPipeServer older = new(2025);
		await using TestPipeServer newer = new(2027, older.Prefix);
		older.Listen();
		newer.Listen();
		await using BridgeClient client = ClientFor(new ReleaseSelection(older.Prefix, "2027", isAddInDeployed: static _ => true));

		Task<TestConnection> accept = newer.AcceptAsync();

		Assert.True(await client.TryConnectAsync(TestContext.Current.CancellationToken));
		_ = await accept;

		Assert.Equal(2027, client.ReleaseYear);
	}

	[Fact]
	public async Task ChosenReleaseWithNoPipeNamesTheReleaseAndDoesNotFallBack()
	{
		await using TestPipeServer other = new(2025);
		other.Listen();
		ReleaseSelection selection = new(other.Prefix, string.Empty);
		selection.Choose(2026);
		await using BridgeClient client = ClientFor(selection);

		InventorBridgeException exception = await Assert.ThrowsAsync<InventorBridgeException>(
			() => client.InvokeAsync<string>(BridgeOperations.Ping, null, TestContext.Current.CancellationToken));

		Assert.Equal(BridgeErrorCodes.NotRunning, exception.Code);
		Assert.Contains("2026", exception.Message);
	}

	[Fact]
	public async Task ChangeOfTheChoiceConnectsToTheNewPipe()
	{
		await using TestPipeServer older = new(2025);
		await using TestPipeServer newer = new(2027, older.Prefix);
		ReleaseSelection selection = new(older.Prefix, string.Empty);
		selection.Choose(2025);
		await using BridgeClient client = ClientFor(selection);

		Task<TestConnection> firstAccept = older.AcceptAsync();
		Assert.True(await client.TryConnectAsync(TestContext.Current.CancellationToken));
		_ = await firstAccept;

		Assert.Equal(2025, client.ReleaseYear);

		selection.Choose(2027);
		Task<TestConnection> secondAccept = newer.AcceptAsync();

		Assert.True(await client.TryConnectAsync(TestContext.Current.CancellationToken));
		_ = await secondAccept;

		Assert.Equal(2027, client.ReleaseYear);
	}

	[Fact]
	public async Task AutomaticSessionDoesNotMoveToAnotherReleaseWhenItsReleaseCloses()
	{
		TestPipeServer older = new(2025);
		await using TestPipeServer newer = new(2027, older.Prefix);
		older.Listen();
		await using BridgeClient client = ClientFor(new ReleaseSelection(older.Prefix, string.Empty));

		Task<TestConnection> accept = older.AcceptAsync();
		Assert.True(await client.TryConnectAsync(TestContext.Current.CancellationToken));
		_ = await accept;

		// Release 2025 closes, and 2027 is now the only pipe.
		await older.DisposeAsync();
		newer.Listen();

		// A call that reached 2027 would wait forever for an answer, so the wait is limited.
		InventorBridgeException exception = await Assert.ThrowsAsync<InventorBridgeException>(
			() => client.InvokeAsync<string>(BridgeOperations.Ping, null, TestContext.Current.CancellationToken)
				.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));

		Assert.Equal(BridgeErrorCodes.ReleaseRequired, exception.Code);
		Assert.Contains("2025", exception.Message);
		Assert.Contains("2027", exception.Message);
	}

	[Fact]
	public async Task AutomaticSessionReconnectsToTheSameReleaseAfterARestart()
	{
		TestPipeServer first = new(2025);
		first.Listen();
		await using BridgeClient client = ClientFor(new ReleaseSelection(first.Prefix, string.Empty));

		Task<TestConnection> accept = first.AcceptAsync();
		Assert.True(await client.TryConnectAsync(TestContext.Current.CancellationToken));
		_ = await accept;

		await first.DisposeAsync();
		await using TestPipeServer restarted = new(2025, first.Prefix);
		restarted.Listen();

		// The dropped pipe shows only on use, so a call (not a connect) makes the client reconnect.
		Task<TestConnection> acceptAgain = restarted.AcceptAsync();
		Task<string> call = client.InvokeAsync<string>(BridgeOperations.Ping, null, TestContext.Current.CancellationToken);
		TestConnection connection = await acceptAgain;
		TestRequest request = await connection.ReadRequestAsync();
		await connection.RespondAsync(request.Id, "pong");

		Assert.Equal("pong", await call.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));
		Assert.Equal(2025, client.ReleaseYear);
	}

	[Fact]
	public async Task OnlyTheLegacyPipeFailsWithBridgeOutdated()
	{
		await using TestPipeServer legacy = new(null);
		legacy.Listen();
		await using BridgeClient client = ClientFor(new ReleaseSelection(legacy.Prefix, string.Empty));

		InventorBridgeException exception = await Assert.ThrowsAsync<InventorBridgeException>(
			() => client.InvokeAsync<string>(BridgeOperations.Ping, null, TestContext.Current.CancellationToken));

		Assert.Equal(BridgeErrorCodes.BridgeOutdated, exception.Code);
	}
}
