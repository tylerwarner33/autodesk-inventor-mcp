using System.Text;

using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The "Always allow" list in the user's own <c>ToolSettings.json</c>: who can add to it, and how a change keeps the
/// 	rest of the file.
/// </summary>
[Trait("Level", "Unit")]
public sealed class AlwaysAllowListTests : IDisposable
{
	private static readonly SafetySettings _filesDecide = new(ReadOnlyTools: false, ConfirmWriteTools: true) { CanAlwaysAllow = true };

	private readonly string _file = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", Guid.NewGuid().ToString("N"), "ToolSettings.json");

	public void Dispose() => Directory.Delete(Path.GetDirectoryName(_file)!, recursive: true);

	private AlwaysAllowList List(SafetySettings? settings = null, PendingConfirmations? confirmations = null)
	{
		_ = Directory.CreateDirectory(Path.GetDirectoryName(_file)!);

		return new AlwaysAllowList(_file, settings ?? _filesDecide, confirmations);
	}

	[Fact]
	public void AddMakesTheFileWhenItDoesNotExist()
	{
		AlwaysAllowList list = List();

		Assert.Null(list.Add("inventor_set_parameter"));

		Assert.True(list.Allows("inventor_set_parameter", removesUnsavedGuard: false));
		Assert.True(SafetySettings.TryReadAlwaysAllow(File.ReadAllText(_file), out IReadOnlyList<string>? tools));
		Assert.Equal(["inventor_set_parameter"], tools);
	}

	[Fact]
	public void AddReplacesTheListAndKeepsTheCommentsAndTheOtherKeys()
	{
		AlwaysAllowList list = List();
		File.WriteAllText(_file, "// Mine.\n{\n\t\"confirmWriteTools\": true, // Ask.\n\t\"alwaysAllowTools\": [\"inventor_stop\"]\n}\n");

		Assert.Null(list.Add("inventor_set_parameter"));

		Assert.Equal(
			"// Mine.\n{\n\t\"confirmWriteTools\": true, // Ask.\n\t\"alwaysAllowTools\": [\"inventor_stop\", \"inventor_set_parameter\"]\n}\n",
			File.ReadAllText(_file));
	}

	[Theory]
	[InlineData("{\n\t\"tools\": \"all\"\n}", "{\n\t\"tools\": \"all\",\n\t\"alwaysAllowTools\": [\"inventor_stop\"]\n}")]
	[InlineData("{\n\t\"tools\": \"all\",\n}", "{\n\t\"tools\": \"all\",\n\t\"alwaysAllowTools\": [\"inventor_stop\"],\n}")]
	[InlineData("{}", "{\n\t\"alwaysAllowTools\": [\"inventor_stop\"]\n}")]
	[InlineData("{\r\n\t\"tools\": \"all\"\r\n}", "{\r\n\t\"tools\": \"all\",\r\n\t\"alwaysAllowTools\": [\"inventor_stop\"]\r\n}")]
	public void AddPutsANewKeyAfterTheLastKey(string before, string after)
	{
		AlwaysAllowList list = List();
		File.WriteAllText(_file, before);

		Assert.Null(list.Add("inventor_stop"));

		Assert.Equal(after, File.ReadAllText(_file));
	}

	[Fact]
	public void AddKeepsTheByteOrderMark()
	{
		AlwaysAllowList list = List();
		File.WriteAllText(_file, "{ \"tools\": \"all\" }", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

		Assert.Null(list.Add("inventor_stop"));

		Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(_file)[..3]);
		Assert.True(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void AddDoesNotChangeAFileThatIsNotCorrect()
	{
		AlwaysAllowList list = List();
		File.WriteAllText(_file, "{ \"tools\": ");

		Assert.NotNull(list.Add("inventor_stop"));

		Assert.Equal("{ \"tools\": ", File.ReadAllText(_file));
	}

	[Fact]
	public void ToolThatRunsCodeCanBeAdded()
	{
		AlwaysAllowList list = List();

		Assert.Null(list.Add("inventor_eval_csharp"));

		Assert.True(list.Allows("inventor_eval_csharp", removesUnsavedGuard: false));
	}

	[Fact]
	public void NothingIsAllowedWhenTheSettingsDoNotLetTheListApply()
	{
		AlwaysAllowList list = List(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true));
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }");

		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));
		Assert.NotNull(list.Add("inventor_stop"));
	}

	[Fact]
	public void ListIsReadAgainForEachCheck()
	{
		AlwaysAllowList list = List(_filesDecide with { AlwaysAllowTools = ["inventor_stop"] });
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }");

		Assert.True(list.Allows("inventor_stop", removesUnsavedGuard: false));

		// The user removes the name while the server runs. It takes effect at once.
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [] }");
		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));

		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"");
		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void EntryThatAHandEditAddsWhileRunningIsNotTrusted()
	{
		AlwaysAllowList list = List();

		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));

		// A snippet that the user allowed runs as the user, so it can write the file.
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }");

		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void UnsavedChangesKeyThatAHandEditSetsWhileRunningIsNotTrusted()
	{
		AlwaysAllowList list = List();
		File.WriteAllText(_file, "{ \"alwaysAllowUnsavedChanges\": true }");

		Assert.False(list.AllowsUnsavedChanges());
	}

	[Fact]
	public void EntryThatAddAddsIsTrusted()
	{
		AlwaysAllowList list = List();

		Assert.Null(list.Add("inventor_stop"));

		Assert.True(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void EntryThatTheUserRemovedAndAHandEditAddedAgainIsNotTrusted()
	{
		AlwaysAllowList list = List(_filesDecide with { AlwaysAllowTools = ["inventor_stop"] });
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }");
		Assert.True(list.Allows("inventor_stop", removesUnsavedGuard: false));

		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [] }");
		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));

		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }");
		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void GrantOfThePanelProcessMakesTheModelProcessTrustTheEntry()
	{
		string folder = Path.Combine(Path.GetDirectoryName(_file)!, "Confirmations");
		PendingConfirmations modelProcess = new(folder, TimeProvider.System);
		PendingConfirmations panelProcess = new(folder, TimeProvider.System);
		AlwaysAllowList list = List(confirmations: modelProcess);

		PendingToken pending = modelProcess.Add("inventor_stop", arguments: null, releaseYear: null, processId: null);

		// The panel process writes the entry. The model process did not see the answer.
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }");
		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));

		panelProcess.Grant(pending.Token);

		Assert.True(list.Allows("inventor_stop", removesUnsavedGuard: false));

		// The entry is trusted for good, and the grant is used up.
		Assert.True(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void GrantForAnotherToolDoesNotMakeTheModelProcessTrustTheEntry()
	{
		string folder = Path.Combine(Path.GetDirectoryName(_file)!, "Confirmations");
		PendingConfirmations modelProcess = new(folder, TimeProvider.System);
		AlwaysAllowList list = List(confirmations: modelProcess);

		PendingToken pending = modelProcess.Add("inventor_stop", arguments: null, releaseYear: null, processId: null);
		new PendingConfirmations(folder, TimeProvider.System).Grant(pending.Token);
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_eval_csharp\"] }");

		Assert.False(list.Allows("inventor_eval_csharp", removesUnsavedGuard: false));
	}

	[Fact]
	public void GrantWithAnUnknownTokenIsNotTrusted()
	{
		string folder = Path.Combine(Path.GetDirectoryName(_file)!, "Confirmations");
		PendingConfirmations modelProcess = new(folder, TimeProvider.System);
		AlwaysAllowList list = List(confirmations: modelProcess);

		_ = modelProcess.Add("inventor_stop", arguments: null, releaseYear: null, processId: null);
		new PendingConfirmations(folder, TimeProvider.System).Grant(Guid.NewGuid().ToString("D"));
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }");

		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void DefaultListAppliesWhenTheFileHasNoList()
	{
		AlwaysAllowList list = List(_filesDecide with { DefaultAlwaysAllowTools = ["inventor_stop"], AlwaysAllowTools = ["inventor_stop"] });

		Assert.True(list.Allows("inventor_stop", removesUnsavedGuard: false));

		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [] }");
		Assert.False(list.Allows("inventor_stop", removesUnsavedGuard: false));
	}

	[Fact]
	public void ToolInTheListCoversItsCallsWithUnsavedChanges()
	{
		AlwaysAllowList list = List(_filesDecide with { AlwaysAllowTools = ["inventor_eval_csharp", "inventor_set_parameters"] });
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_eval_csharp\", \"inventor_set_parameters\"] }");

		Assert.True(list.Allows("inventor_eval_csharp", removesUnsavedGuard: true));
		Assert.True(list.Allows("inventor_set_parameters", removesUnsavedGuard: true));
	}

	[Fact]
	public void UnsavedChangesKeyIsWrittenNextToTheList()
	{
		AlwaysAllowList list = List();
		File.WriteAllText(_file, "{\n\t\"alwaysAllowTools\": [\"inventor_stop\"] // Mine.\n}\n");

		Assert.False(list.AllowsUnsavedChanges());
		Assert.Null(list.AllowUnsavedChanges());

		Assert.True(list.AllowsUnsavedChanges());
		Assert.Equal(
			"{\n\t\"alwaysAllowTools\": [\"inventor_stop\"],\n\t\"alwaysAllowUnsavedChanges\": true // Mine.\n}\n",
			File.ReadAllText(_file));
	}

	[Fact]
	public void UnsavedChangesKeyFalseIsReplaced()
	{
		AlwaysAllowList list = List();
		File.WriteAllText(_file, "{ \"alwaysAllowUnsavedChanges\": false }");

		Assert.Null(list.AllowUnsavedChanges());

		Assert.Equal("{ \"alwaysAllowUnsavedChanges\": true }", File.ReadAllText(_file));
	}

	[Fact]
	public void UnsavedChangesAreNotAllowedWhenTheSettingsDoNotLetTheListApply()
	{
		AlwaysAllowList list = List(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true));
		File.WriteAllText(_file, "{ \"alwaysAllowUnsavedChanges\": true }");

		Assert.False(list.AllowsUnsavedChanges());
		Assert.NotNull(list.AllowUnsavedChanges());
	}

	[Fact]
	public void CloseThatThrowsAwayUnsavedChangesIsNeverAllowed()
	{
		AlwaysAllowList list = List(_filesDecide with { AlwaysAllowTools = ["inventor_close_documents"] });
		File.WriteAllText(_file, "{ \"alwaysAllowTools\": [\"inventor_close_documents\"] }");

		Assert.True(list.Allows("inventor_close_documents", removesUnsavedGuard: false));
		Assert.False(list.Allows("inventor_close_documents", removesUnsavedGuard: true));
		Assert.False(list.CanAllow("inventor_close_documents", removesUnsavedGuard: true));
	}
}
