using InventorMcp.Contracts;
using InventorMcp.Server.Bridge;

namespace InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	What the server does when <c>INVENTORMCP_RELEASE</c> holds one year or a list of years, and how the variable and
/// 	the choice of a tool combine, with fake pipes that carry release names.
/// </summary>
/// <remarks>
/// 	The variable is a strong preference, not a hard pin. A listed release that runs is used. When no listed release
/// 	runs and another release does, the server asks for a choice and connects to nothing. When nothing runs, Inventor
/// 	is not running.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class ReleaseSelectionEnvironmentTests
{
	private const string Prefix = "InventorMcp.Test.SelectionEnvironment";

	private const string PlannedRule = "The planned rule for INVENTORMCP_RELEASE. See Docs/Tasks/Tool-Settings-Plan.md, \"Logic changes for the release variable\".";

	private static ReleaseSelection Selection(string environmentValue = "", params string[] pipes) =>
		new(Prefix, environmentValue, () => pipes, static _ => true, static instance => $"process {instance.ProcessId} (started test)", static _ => false);

	private static string Pipe(int year, int processId = 100) => BridgeProtocol.PipeNameFor(year, processId, Prefix);

	[Fact]
	public void VariableOfARunningReleaseIsUsedWhenItIsTheOnlyPipe()
	{
		PipeResolution resolution = Selection("2025", Pipe(2025)).Resolve();

		Assert.Equal(Pipe(2025), resolution.PipeName);
		Assert.Equal(2025, resolution.ReleaseYear);
	}

	[Fact]
	public void VariableOfARunningReleaseIsUsedWhenAnotherReleaseAlsoRuns()
	{
		PipeResolution resolution = Selection("2025", Pipe(2025), Pipe(2027)).Resolve();

		Assert.Equal(Pipe(2025), resolution.PipeName);
		Assert.Equal(2025, resolution.ReleaseYear);
	}

	[Fact]
	public void VariableOfAReleaseThatIsNotRunningIsNotRunningWhenNothingRuns()
	{
		PipeResolution resolution = Selection("2026").Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.NotRunning, resolution.ErrorCode);
	}

	[Fact(Skip = PlannedRule)]
	public void VariableOfAReleaseThatIsNotRunningAsksForAChoiceWhenOneOtherReleaseRuns()
	{
		PipeResolution resolution = Selection("2026", Pipe(2025)).Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.ReleaseRequired, resolution.ErrorCode);
		Assert.Contains("2026", resolution.Message);
		Assert.Contains("2025", resolution.Message);
	}

	[Fact(Skip = PlannedRule)]
	public void VariableOfAReleaseThatIsNotRunningAsksForAChoiceWhenTwoOtherReleasesRun()
	{
		PipeResolution resolution = Selection("2026", Pipe(2025), Pipe(2027)).Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.ReleaseRequired, resolution.ErrorCode);
		Assert.Contains("2026", resolution.Message);
		Assert.Contains("2025", resolution.Message);
		Assert.Contains("2027", resolution.Message);
	}

	[Fact(Skip = PlannedRule)]
	public void ListUsesTheOneListedReleaseThatRuns()
	{
		PipeResolution resolution = Selection("2025,2027", Pipe(2027)).Resolve();

		Assert.Equal(Pipe(2027), resolution.PipeName);
		Assert.Equal(2027, resolution.ReleaseYear);
	}

	[Fact(Skip = PlannedRule)]
	public void ListUsesTheListedReleaseAndIgnoresAReleaseThatIsNotListed()
	{
		PipeResolution resolution = Selection("2025,2027", Pipe(2026), Pipe(2027)).Resolve();

		Assert.Equal(Pipe(2027), resolution.PipeName);
		Assert.Equal(2027, resolution.ReleaseYear);
	}

	[Fact]
	public void ListAsksForAChoiceWhenTwoListedReleasesRun()
	{
		PipeResolution resolution = Selection("2025,2027", Pipe(2025), Pipe(2027)).Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.ReleaseRequired, resolution.ErrorCode);
	}

	[Fact]
	public void ListAsksForAChoiceWhenNoListedReleaseRunsAndAnotherReleaseRuns()
	{
		PipeResolution resolution = Selection("2025,2027", Pipe(2026)).Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.ReleaseRequired, resolution.ErrorCode);
		Assert.Contains("2026", resolution.Message);
	}

	[Fact(Skip = PlannedRule)]
	public void ListIsNotRunningWhenNothingRuns()
	{
		PipeResolution resolution = Selection("2025,2027").Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(BridgeErrorCodes.NotRunning, resolution.ErrorCode);
	}

	[Theory]
	[InlineData("abc")]
	[InlineData("2099")]
	[InlineData("2025,abc")]
	public void ValueThatIsNotAReleaseAsksForAChoice(string environmentValue)
	{
		PipeResolution resolution = Selection(environmentValue, Pipe(2025)).Resolve();

		Assert.Equal(BridgeErrorCodes.ReleaseRequired, resolution.ErrorCode);
		Assert.Contains(environmentValue, resolution.Message);
	}

	[Fact]
	public void ChoiceOfAToolForAReleaseThatIsNotRunningWinsOverTheVariableOfARunningRelease()
	{
		ReleaseSelection selection = Selection("2025", Pipe(2025), Pipe(2027));

		selection.Choose(2026);

		PipeResolution resolution = selection.Resolve();

		Assert.Null(resolution.PipeName);
		Assert.Equal(2026, resolution.ReleaseYear);
		Assert.Equal(BridgeErrorCodes.NotRunning, resolution.ErrorCode);
	}

	[Fact]
	public void ChoiceOfAToolForAReleaseThatIsNotListedWinsOverTheVariable()
	{
		ReleaseSelection selection = Selection("2025", Pipe(2025), Pipe(2027));

		selection.Choose(2027);

		Assert.Equal(Pipe(2027), selection.Resolve().PipeName);
	}

	[Fact]
	public void ClearedChoiceReturnsToTheVariable()
	{
		ReleaseSelection selection = Selection("2025", Pipe(2025), Pipe(2027));

		selection.Choose(2027);

		Assert.Equal(Pipe(2027), selection.Resolve().PipeName);

		selection.Choose(null);

		Assert.Equal(Pipe(2025), selection.Resolve().PipeName);
	}
}
