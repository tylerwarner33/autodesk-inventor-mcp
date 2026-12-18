using System.Text.Json;

using TylerWarner.InventorMcp.Server.McpTools;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The result of <c>inventor_vault_status</c>, from the JSON that its snippet returns.
/// </summary>
[Trait("Level", "Unit")]
public sealed class VaultStatusTests
{
	[Theory]
	[InlineData("kStatusNotInVault", "not in the vault")]
	[InlineData("kStatusNotCheckedOut", "checked in")]
	[InlineData("kStatusCheckedOutToCurrentUser", "checked out to this user")]
	[InlineData("kStatusCheckedOutToOtherUser", "checked out to a different user")]
	[InlineData("kStatusPermissionDenied", "permission denied")]
	[InlineData("kStatusSystemError", "unknown")]
	[InlineData(null, "unknown")]
	public void StatusHasTheWordsOfVault(string? status, string expected) =>
		Assert.Equal(expected, InventorTool.VaultStatusName(status));

	[Fact]
	public void NextOffsetIsGivenOnlyWhenFilesAreLeft()
	{
		JsonElement page = Describe("""{ "signedIn": true, "read": 1, "total": 3, "results": [{ "file": "Part.ipt", "status": "kStatusNotCheckedOut", "readOnlyFile": true, "error": null }], "project": "Vault.ipj", "vaultProject": true }""", first: 1);

		Assert.Equal(2, page.GetProperty("nextOffset").GetInt32());
		Assert.Equal("checked in", page.GetProperty("files")[0].GetProperty("status").GetString());
		Assert.True(page.GetProperty("files")[0].GetProperty("readOnlyFile").GetBoolean());

		JsonElement last = Describe("""{ "signedIn": true, "read": 1, "total": 3, "results": [], "project": "Vault.ipj", "vaultProject": true }""", first: 2);

		Assert.Equal(JsonValueKind.Null, last.GetProperty("nextOffset").ValueKind);
	}

	[Fact]
	public void ProjectThatIsNotAVaultProjectGivesANote()
	{
		JsonElement result = Describe("""{ "signedIn": true, "read": 0, "total": 0, "results": [], "project": "Default.ipj", "vaultProject": false }""", first: 0);

		Assert.Contains("not a Vault project", result.GetProperty("note").GetString(), StringComparison.Ordinal);
	}

	[Fact]
	public void SignInIsNotKnownWhenNoFileWasRead()
	{
		JsonElement result = Describe("""{ "signedIn": null, "read": 0, "total": 0, "results": [], "project": "Vault.ipj", "vaultProject": true }""", first: 0);

		Assert.Equal(JsonValueKind.Null, result.GetProperty("signedIn").ValueKind);
		Assert.Equal(JsonValueKind.Null, result.GetProperty("note").ValueKind);
	}

	[Fact]
	public void NotSignedInGivesNoStatusAndAsksForTheUser()
	{
		JsonElement result = Describe("""{ "signedIn": false, "read": 1, "total": 3, "results": [] }""", first: 0);

		Assert.False(result.GetProperty("signedIn").GetBoolean());
		Assert.False(result.TryGetProperty("files", out _));
		Assert.Contains("Ask the user to sign in", result.GetProperty("message").GetString(), StringComparison.Ordinal);
	}

	[Fact]
	public void ErrorOfTheSnippetIsReturnedAsItIs() =>
		Assert.Equal("vault-add-in-not-loaded", Describe("""{ "error": "vault-add-in-not-loaded" }""", first: 0).GetProperty("error").GetString());

	private static JsonElement Describe(string json, int first) =>
		JsonSerializer.SerializeToElement(InventorTool.DescribeVaultStatus(JsonElement.Parse(json), first));
}
