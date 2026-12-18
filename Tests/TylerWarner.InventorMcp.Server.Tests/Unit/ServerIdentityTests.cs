using System.Text;

using ModelContextProtocol.Protocol;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The identity that the server sends in the initialize response, and the data folder of each user.
/// </summary>
[Trait("Level", "Unit")]
public sealed class ServerIdentityTests
{
	private static readonly byte[] _pngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G'];

	[Fact]
	public void TheIdentityHasTheNameAndTheTitle()
	{
		Implementation identity = ServerIdentity.Create();

		Assert.Equal("tylerwarner-inventor-mcp", identity.Name);
		Assert.Equal("TylerWarner Inventor MCP", identity.Title);
		Assert.False(string.IsNullOrWhiteSpace(identity.Version));
		Assert.StartsWith("https://", identity.WebsiteUrl, StringComparison.Ordinal);
	}

	[Fact]
	public void EachIconIsADataUriThatDecodes()
	{
		IList<Icon>? icons = ServerIdentity.Create().Icons;

		Assert.NotNull(icons);
		Assert.Equal(3, icons.Count);

		foreach (Icon icon in icons)
		{
			string prefix = $"data:{icon.MimeType};base64,";
			Assert.StartsWith(prefix, icon.Source, StringComparison.Ordinal);

			byte[] bytes = Convert.FromBase64String(icon.Source[prefix.Length..]);

			if (icon.MimeType == "image/png")
				Assert.Equal(_pngSignature, bytes[.._pngSignature.Length]);
			else
				Assert.StartsWith("<svg ", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
		}
	}

	[Fact]
	public void TheDataFolderIsBelowTheVendorFolder()
	{
		Assert.EndsWith(Path.Combine("TylerWarner", "InventorMcp"), DataFolder.FullPath, StringComparison.Ordinal);
		Assert.Equal(@"%LOCALAPPDATA%\TylerWarner\InventorMcp", DataFolder.DisplayPath);
	}
}
