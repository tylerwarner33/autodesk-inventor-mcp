using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The order of the package versions, which must be the order of NuGet.
/// </summary>
[Trait("Level", "Unit")]
public sealed class PackageVersionTests
{
	[Theory]
	[InlineData("5.1.0", "5.0.9")]
	[InlineData("5.10.0", "5.9.0")]
	[InlineData("5.1.0", "5.1.0-preview.9")]
	[InlineData("5.1.0-preview.10", "5.1.0-preview.2")]
	[InlineData("5.1.0-preview.1", "5.1.0-dev.20261228215236")]
	[InlineData("5.1.0-preview.1", "5.1.0-preview")]
	[InlineData("5.1.0-preview", "5.1.0-1")]
	[InlineData("5.2.0-preview.1", "5.1.0")]
	public void NewerVersionIsAfterTheOlderOne(string newer, string older)
	{
		Assert.True(PackageVersion.Parse(newer)!.IsNewerThan(PackageVersion.Parse(older)));
		Assert.False(PackageVersion.Parse(older)!.IsNewerThan(PackageVersion.Parse(newer)));
	}

	[Theory]
	[InlineData("5.1.0", "5.1.0")]
	[InlineData("5.1.0-preview.1", "5.1.0-Preview.1")]
	[InlineData("5.1.0", "5.1.0+0a1b2c")]
	public void SameVersionIsNotNewer(string left, string right)
	{
		Assert.False(PackageVersion.Parse(left)!.IsNewerThan(PackageVersion.Parse(right)));
		Assert.False(PackageVersion.Parse(right)!.IsNewerThan(PackageVersion.Parse(left)));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("unknown")]
	[InlineData("5.1")]
	[InlineData("5.1.0 install; calc")]
	[InlineData("5.1.0-preview.1\n")]
	[InlineData("5.1.0-$(calc)")]
	[InlineData("5.1.0-preview..1")]
	public void TextThatIsNoVersionGivesNull(string? text) => Assert.Null(PackageVersion.Parse(text));

	[Fact]
	public void TextHasNoBuildData() => Assert.Equal("5.1.0-preview.1", PackageVersion.Parse("5.1.0-preview.1+0a1b2c")!.ToString());
}
