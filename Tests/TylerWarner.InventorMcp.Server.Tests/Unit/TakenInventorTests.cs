using System.Text.Json;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The answer of the add-in when another program got a hidden Inventor through COM.
/// </summary>
[Trait("Level", "Unit")]
public sealed class TakenInventorTests
{
	[Theory]
	[InlineData("""{"result":0,"start":"taken"}""", true)]
	[InlineData("""{"result":0,"start":null}""", false)]
	[InlineData("""{"result":0,"start":"1"}""", false)]
	[InlineData("""{"result":0}""", false)]
	public void OnlyTheAnswerOfTheAddInMeansTaken(string answer, bool expected) =>
		Assert.Equal(expected, InventorTool.IsTaken(JsonDocument.Parse(answer).RootElement));

	[Fact]
	public void TakenInventorIsNotUsedAndNotClosedByThisServer()
	{
		ReleaseSelection selection = new($"InventorMcp.Test.{Guid.NewGuid():N}", string.Empty);
		selection.ChooseProcess(2026, 1234);
		StartedInventors started = new(static _ => DateTime.UnixEpoch);
		started.Add(1234);

		using HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);

		string result = JsonSerializer.Serialize(InventorTool.GiveUpTaken(selection, started, jobs, 1234));

		Assert.Contains("inventor-taken", result, StringComparison.Ordinal);
		Assert.Contains("version 2026 and hidden set to true", result, StringComparison.Ordinal);
		Assert.False(started.Contains(1234));
		Assert.Null(selection.ChosenProcessId);
		Assert.Null(selection.Chosen);
	}

	/// <summary>
	/// 	A call (ex. inventor_use_release) can move the session while the shield runs.
	/// </summary>
	[Fact]
	public void TakenInventorKeepsTheChoiceThatAnotherCallMade()
	{
		ReleaseSelection selection = new($"InventorMcp.Test.{Guid.NewGuid():N}", string.Empty);
		selection.ChooseProcess(2026, 5678);
		StartedInventors started = new(static _ => DateTime.UnixEpoch);

		using HiddenInventorJobs jobs = new(NullLogger<HiddenInventorJobs>.Instance);

		string result = JsonSerializer.Serialize(InventorTool.GiveUpTaken(selection, started, jobs, 1234, year: 2027));

		Assert.Contains("version 2027 and hidden set to true", result, StringComparison.Ordinal);
		Assert.Equal(5678, selection.ChosenProcessId);
	}
}
