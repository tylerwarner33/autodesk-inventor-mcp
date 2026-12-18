using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The pipe name of each Inventor process, and the bridge version of the handshake.
/// </summary>
[Trait("Level", "Unit")]
public sealed class PipeNameTests
{
	private const string Prefix = "TylerWarner.InventorMcp.Bridge";

	[Theory]
	[InlineData(2025, 4242, "TylerWarner.InventorMcp.Bridge.2025.4242")]
	[InlineData(2026, 1, "TylerWarner.InventorMcp.Bridge.2026.1")]
	[InlineData(2027, 99999, "TylerWarner.InventorMcp.Bridge.2027.99999")]
	public void EachProcessHasItsOwnPipe(int year, int processId, string expected) =>
		Assert.Equal(expected, BridgeProtocol.PipeNameFor(year, processId));

	[Fact]
	public void TwoProcessesOfOneReleaseHaveTwoNames() =>
		Assert.NotEqual(BridgeProtocol.PipeNameFor(2026, 10), BridgeProtocol.PipeNameFor(2026, 11));

	[Fact]
	public void ANameRoundTrips()
	{
		Assert.True(BridgeProtocol.TryParsePipeName(BridgeProtocol.PipeNameFor(2026, 12345), Prefix, out int year, out int processId));
		Assert.Equal(2026, year);
		Assert.Equal(12345, processId);
	}

	[Theory]
	[InlineData("TylerWarner.InventorMcp.Bridge")]
	[InlineData("TylerWarner.InventorMcp.Bridge.2026")]
	[InlineData("TylerWarner.InventorMcp.Bridge.v3.2026.1")]
	[InlineData("SomethingElse.2026.1")]
	[InlineData("TylerWarner.InventorMcp.Bridge.2026.12.7")]
	[InlineData("TylerWarner.InventorMcp.Bridge.abc.1")]
	[InlineData("TylerWarner.InventorMcp.Bridge.2026.xyz")]
	[InlineData("TylerWarner.InventorMcp.Bridge.2026x.1")]
	[InlineData("TylerWarner.InventorMcp.Bridge.-1.1")]
	[InlineData("TylerWarner.InventorMcp.BridgeExtra.2026.1")]
	public void AnythingElseIsNotABridgePipe(string name)
	{
		Assert.False(BridgeProtocol.TryParsePipeName(name, Prefix, out int year, out int processId));
		Assert.Equal(0, year);
		Assert.Equal(0, processId);
	}

	[Theory]
	[InlineData("3", null)]
	[InlineData("2", BridgeErrorCodes.BridgeOutdated)]
	[InlineData("", BridgeErrorCodes.BridgeOutdated)]
	[InlineData(null, BridgeErrorCodes.BridgeOutdated)]
	[InlineData("4", BridgeErrorCodes.VersionMismatch)]
	public void TheHandshakeVersionMustMatch(string? addInVersion, string? expected) =>
		Assert.Equal(expected, BridgeClient.VersionMismatch(addInVersion, "pipe")?.Code);

	[Fact]
	public void ProtocolVersionIsThree() => Assert.Equal(3, BridgeProtocol.Version);
}
