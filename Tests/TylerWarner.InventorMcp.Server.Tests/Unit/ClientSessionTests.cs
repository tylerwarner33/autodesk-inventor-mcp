using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

[Trait("Level", "Unit")]
public sealed class ClientSessionTests
{
	[Theory]
	[InlineData("sdk-cli", 3, true)]
	// A key press of a person, in an interactive session that inherits the variable.
	[InlineData("sdk-cli", 1300, false)]
	[InlineData("cli", 3, false)]
	[InlineData("claude-vscode", 3, false)]
	[InlineData("", 3, false)]
	[InlineData(null, 3, false)]
	public void OnlyAFastCancelInPrintModeHasNoPerson(string? entrypoint, int milliseconds, bool expected) =>
		Assert.Equal(expected, new ClientSession(entrypoint).ClosedWithNoPerson(TimeSpan.FromMilliseconds(milliseconds)));

	[Theory]
	[InlineData("RegistryVersion29.0", 2025)]
	[InlineData("RegistryVersion31.0", 2027)]
	[InlineData("RegistryVersion28.0", null)]
	[InlineData("RegistryVersion", null)]
	[InlineData("29.0", null)]
	public void RegistryVersionGivesTheSupportedYear(string registryVersion, int? expected) =>
		Assert.Equal(expected, InventorInstallations.ParseRegistryVersion(registryVersion));
}
