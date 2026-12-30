using System.Text.Json;

using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The pending write calls of the confirmation panel, which two server processes share through files.
/// </summary>
[Trait("Level", "Unit")]
public sealed class PendingConfirmationsTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", Guid.NewGuid().ToString("N"));

	private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

	private static readonly Dictionary<string, JsonElement> _arguments = new(StringComparer.Ordinal)
	{
		["under"] = JsonSerializer.SerializeToElement(@"C:\Work"),
		["allowUnsavedChanges"] = JsonSerializer.SerializeToElement(true)
	};

	public void Dispose()
	{
		if (Directory.Exists(_folder))
			Directory.Delete(_folder, recursive: true);
	}

	[Fact]
	public void TokenGivesTheCallOneTime()
	{
		PendingConfirmations confirmations = new(_folder, _time);

		PendingToken pending = confirmations.Add("inventor_close_documents", _arguments, releaseYear: 2027, processId: 4242);

		PendingCall call = Assert.IsType<PendingCall>(confirmations.Take(pending.Token, pending.Digest));

		Assert.Equal("inventor_close_documents", call.Tool);
		Assert.Equal(@"C:\Work", call.Arguments["under"].GetString());
		Assert.True(call.Arguments["allowUnsavedChanges"].GetBoolean());
		Assert.Equal(2027, call.ReleaseYear);
		Assert.Equal(4242, call.ProcessId);
		Assert.Null(confirmations.Take(pending.Token, pending.Digest));
	}

	[Fact]
	public void AnotherProcessSeesTheToken()
	{
		// Claude Desktop sends the write call to one server process and the answer of the panel to another.
		PendingToken pending = new PendingConfirmations(_folder, _time).Add("inventor_stop", null, releaseYear: null, processId: null);

		PendingCall call = Assert.IsType<PendingCall>(new PendingConfirmations(_folder, _time).Take(pending.Token, pending.Digest));

		Assert.Equal("inventor_stop", call.Tool);
		Assert.Empty(call.Arguments);
		Assert.Null(call.ReleaseYear);
	}

	[Fact]
	public void ExpiredTokenIsRefused()
	{
		PendingConfirmations confirmations = new(_folder, _time);

		PendingToken pending = confirmations.Add("inventor_stop", null, releaseYear: null, processId: null);
		_time.Advance(PendingConfirmations.Lifetime + TimeSpan.FromSeconds(1));

		Assert.Null(confirmations.Take(pending.Token, pending.Digest));
		Assert.Empty(Directory.EnumerateFiles(_folder));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("not-a-token")]
	[InlineData(@"..\..\ToolSettings")]
	[InlineData("00000000-0000-0000-0000-000000000000")]
	public void TokenThatIsNotAPendingCallIsRefused(string? token)
	{
		PendingConfirmations confirmations = new(_folder, _time);
		PendingToken pending = confirmations.Add("inventor_stop", null, releaseYear: null, processId: null);

		Assert.Null(confirmations.Take(token, pending.Digest));
		_ = Assert.Single(Directory.EnumerateFiles(_folder));
	}

	[Fact]
	public void FileNameDoesNotHoldTheToken()
	{
		// A program that lists the folder must not learn a token, so it cannot answer for the user.
		PendingToken pending = new PendingConfirmations(_folder, _time).Add("inventor_stop", null, releaseYear: null, processId: null);

		string file = Assert.Single(Directory.EnumerateFiles(_folder));

		Assert.DoesNotContain(pending.Token, Path.GetFileName(file), StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain(pending.Token, File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void CallThatChangedOnDiskDoesNotRun()
	{
		PendingConfirmations confirmations = new(_folder, _time);
		PendingToken pending = confirmations.Add("inventor_set_parameter", _arguments, releaseYear: null, processId: null);
		string file = Assert.Single(Directory.EnumerateFiles(_folder));

		// Another program puts a different tool in the file after the panel showed the call.
		File.WriteAllText(file, File.ReadAllText(file).Replace("inventor_set_parameter", "inventor_eval_csharp", StringComparison.Ordinal));

		Assert.Null(confirmations.Take(pending.Token, pending.Digest));
		Assert.Empty(Directory.EnumerateFiles(_folder));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
	public void WrongDigestIsRefusedAndUsesTheToken(string? digest)
	{
		PendingConfirmations confirmations = new(_folder, _time);
		PendingToken pending = confirmations.Add("inventor_stop", null, releaseYear: null, processId: null);

		Assert.Null(confirmations.Take(pending.Token, digest));
		Assert.Null(confirmations.Take(pending.Token, pending.Digest));
	}

	[Fact]
	public void GrantOfTheOtherProcessCounts()
	{
		// The process of the model stores the call. The process of the panel gets "Always allow".
		PendingConfirmations model = new(_folder, _time);
		PendingConfirmations panel = new(_folder, _time);
		PendingToken pending = model.Add("inventor_set_parameter", null, releaseYear: null, processId: null);

		Assert.NotNull(panel.Take(pending.Token, pending.Digest));
		panel.Grant(pending.Token);

		Assert.False(model.HasGrant("inventor_eval_csharp", PendingConfirmations.WriteKind));
		Assert.True(model.HasGrant("inventor_set_parameter", PendingConfirmations.WriteKind));
		Assert.False(model.HasGrant("inventor_set_parameter", PendingConfirmations.WriteKind));
	}

	[Fact]
	public void GrantWithoutTheTokenDoesNotCount()
	{
		PendingConfirmations model = new(_folder, _time);
		_ = model.Add("inventor_set_parameter", null, releaseYear: null, processId: null);
		string pending = Path.GetFileNameWithoutExtension(Assert.Single(Directory.EnumerateFiles(_folder)));

		// A program that writes files as the user knows the file name, but not the token.
		File.WriteAllText(Path.Combine(_folder, pending + ".grant"), pending);
		new PendingConfirmations(_folder, _time).Grant(Guid.NewGuid().ToString("D"));

		Assert.False(model.HasGrant("inventor_set_parameter", PendingConfirmations.WriteKind));
	}

	[Fact]
	public void AnotherProcessSeesTheAnswer()
	{
		PendingConfirmations panel = new(_folder, _time);
		PendingToken pending = new PendingConfirmations(_folder, _time).Add("inventor_start", null, releaseYear: null, processId: null, PendingConfirmations.StartModeKind);

		Assert.Equal(QuestionState.Waiting, panel.StateOf(pending.Token));

		Assert.NotNull(panel.Take(pending.Token, pending.Digest));
		panel.RecordAnswer(pending.Token, "hidden", saved: true);

		Assert.Equal(new QuestionState(IsWaiting: false, "hidden", Saved: true), new PendingConfirmations(_folder, _time).StateOf(pending.Token));
	}

	[Fact]
	public void OnePageTellsTheModelHowACallEnded()
	{
		PendingConfirmations confirmations = new(_folder, _time);
		string token = confirmations.Add("inventor_eval_csharp", null, releaseYear: null, processId: null).Token;

		Assert.Null(confirmations.RunOf(token));
		Assert.Null(confirmations.RunOf(null));
		Assert.False(confirmations.ClaimMessage(token));

		confirmations.StartRun(token);
		Assert.Null(confirmations.RunOf(token)!.Ended);
		Assert.False(confirmations.ClaimMessage(token));

		confirmations.EndRun(token, failed: true, notResponding: 42);
		ConfirmedRun run = confirmations.RunOf(token)!;
		_ = Assert.NotNull(run.Ended);
		Assert.True(run.Failed);
		Assert.Equal(42, run.NotResponding);
		Assert.True(confirmations.ClaimMessage(token));
		Assert.False(confirmations.ClaimMessage(token));
	}

	[Fact]
	public void MessageAboutAnOldCallIsNotSent()
	{
		PendingConfirmations confirmations = new(_folder, _time);
		string token = confirmations.Add("inventor_eval_csharp", null, releaseYear: null, processId: null).Token;
		confirmations.StartRun(token);

		// A call can run longer than the time to answer.
		_time.Advance(PendingConfirmations.Lifetime * 3);
		confirmations.RemoveExpired();
		Assert.NotNull(confirmations.RunOf(token));

		confirmations.EndRun(token, failed: false, notResponding: null);
		_time.Advance(PendingConfirmations.Lifetime + TimeSpan.FromSeconds(1));
		Assert.False(confirmations.ClaimMessage(token));

		_time.Advance(PendingConfirmations.Lifetime);
		confirmations.RemoveExpired();
		Assert.Null(confirmations.RunOf(token));
	}

	[Fact]
	public void ExpiredOrUnknownQuestionIsClosed()
	{
		PendingConfirmations confirmations = new(_folder, _time);
		PendingToken pending = confirmations.Add("inventor_stop", null, releaseYear: null, processId: null);
		_time.Advance(PendingConfirmations.Lifetime + TimeSpan.FromSeconds(1));

		Assert.Equal(QuestionState.Closed, confirmations.StateOf(pending.Token));
		Assert.Equal(QuestionState.Closed, confirmations.StateOf(Guid.NewGuid().ToString("D")));
		Assert.Equal(QuestionState.Closed, confirmations.StateOf(@"..\..\ToolSettings"));
		Assert.Equal(QuestionState.Closed, confirmations.StateOf(null));
	}

	[Fact]
	public void AnswerStaysLongerThanAPendingCall()
	{
		PendingConfirmations confirmations = new(_folder, _time);
		PendingToken pending = confirmations.Add("inventor_stop", null, releaseYear: null, processId: null);
		Assert.NotNull(confirmations.Take(pending.Token, pending.Digest));
		confirmations.RecordAnswer(pending.Token, "deny");

		_time.Advance(TimeSpan.FromDays(1));
		confirmations.RemoveExpired();
		Assert.Equal("deny", confirmations.StateOf(pending.Token).Answer);

		_time.Advance(PendingConfirmations.AnswerLifetime);
		confirmations.RemoveExpired();
		Assert.Equal(QuestionState.Closed, confirmations.StateOf(pending.Token));
	}

	[Fact]
	public void ApprovalWorksOneTimeAndOnlyInTheProcessThatGaveTheToken()
	{
		PendingConfirmations model = new(_folder, _time);
		PendingConfirmations panel = new(_folder, _time);
		PendingToken pending = model.Add("inventor_stop", StopArguments("""{"processId":5,"endNotResponding":false}"""), releaseYear: 2025, processId: 5);

		Assert.False(model.TakeApproval("inventor_stop", StopArguments("""{"processId":5}""")));
		panel.Approve(pending.Token, "inventor_stop", StopArguments("""{"processId":5}"""));

		Assert.False(panel.TakeApproval("inventor_stop", StopArguments("""{"processId":5}""")));
		Assert.False(model.TakeApproval("inventor_stop", StopArguments("""{"processId":6}""")));
		Assert.False(model.TakeApproval("inventor_stop", StopArguments("""{"processId":5,"endNotResponding":true}""")));

		// An argument that is false is the same as one that is absent.
		Assert.True(model.TakeApproval("inventor_stop", StopArguments("""{"processId":5}""")));
		Assert.False(model.TakeApproval("inventor_stop", StopArguments("""{"processId":5}""")));
	}

	[Fact]
	public void OldApprovalAndForgedRecordsDoNotCount()
	{
		PendingConfirmations model = new(_folder, _time);
		PendingToken old = model.Add("inventor_stop", StopArguments("""{"processId":5}"""), releaseYear: 2025, processId: 5);
		model.Approve(old.Token, "inventor_stop", StopArguments("""{"processId":5}"""));
		_time.Advance(PendingConfirmations.Lifetime + TimeSpan.FromSeconds(1));
		Assert.False(model.TakeApproval("inventor_stop", StopArguments("""{"processId":5}""")));

		_ = model.Add("inventor_stop", StopArguments("""{"processId":7}"""), releaseYear: 2025, processId: 7);
		string file = Path.GetFileNameWithoutExtension(Directory.GetFiles(_folder, "*.json").Last(path => File.ReadAllText(path).Contains('7', StringComparison.Ordinal)));
		File.WriteAllText(Path.Combine(_folder, file + ".approval"), $"{Guid.NewGuid():D}\n{PendingConfirmations.DigestOf("inventor_stop", """{"processId":7}""")} {_time.GetUtcNow():O}");
		File.WriteAllText(Path.Combine(_folder, file + ".hung"), $"{Guid.NewGuid():D}\n7");

		Assert.False(model.TakeApproval("inventor_stop", StopArguments("""{"processId":7}""")));
		Assert.False(model.DidNotRespond(7));
	}

	[Fact]
	public void HungInventorOfThePanelProcessIsKnownInTheProcessThatGaveTheToken()
	{
		PendingConfirmations model = new(_folder, _time);
		PendingConfirmations panel = new(_folder, _time);
		PendingToken pending = model.Add("inventor_eval_csharp", arguments: null, releaseYear: 2025, processId: 5);
		panel.RecordNotResponding(pending.Token, 5);

		Assert.True(model.DidNotRespond(5));
		Assert.False(model.DidNotRespond(6));
		Assert.False(panel.DidNotRespond(5));
	}

	/// <summary>
	/// 	The panel process asks to end the Inventor that a confirmed call hangs in. The process of the model owns it, and
	/// 	knows only the token of the first question.
	/// </summary>
	[Fact]
	public async Task ClickOnEndInventorReachesTheProcessThatOwnsIt()
	{
		PendingConfirmations model = new(_folder, _time);
		PendingConfirmations panel = new(_folder, _time);
		PendingToken write = model.Add("inventor_eval_csharp", arguments: null, releaseYear: 2025, processId: 5, canEnd: true);
		Assert.True(panel.Take(write.Token, write.Digest)!.CanEnd);
		Assert.Null(panel.FirstTokenOf(write.Token));

		PendingToken question = panel.Add("inventor_stop", StopArguments("""{"processId":5,"endNotResponding":true}"""), releaseYear: 2025, processId: 5, firstToken: write.Token);
		Assert.False(panel.Take(question.Token, question.Digest)!.CanEnd);
		string first = panel.FirstTokenOf(question.Token)!;
		Assert.Equal(write.Token, first);

		List<int> ended = [];
		using HungInventorEnder ender = new(
			model,
			(processId, _) =>
			{
				ended.Add(processId);
				return ended.Count == 1 ? Task.FromResult<object>(new { status = "ended" }) : throw new InvalidOperationException("No access.");
			},
			_time,
			NullLogger<HungInventorEnder>.Instance);
		await ender.StartAsync(TestContext.Current.CancellationToken);

		panel.RequestEnd(first, 5);
		Assert.Contains("ended", await ResultAsync(), StringComparison.Ordinal);
		Assert.False(panel.WithdrawEnd(first));
		Assert.Equal([5], ended);

		// An error does not stop the server.
		File.Delete(Assert.Single(Directory.GetFiles(_folder, "*.ended")));
		panel.RequestEnd(first, 5);
		Assert.Contains("not-ended", await ResultAsync(), StringComparison.Ordinal);

		await ender.StopAsync(TestContext.Current.CancellationToken);

		async Task<string> ResultAsync()
		{
			await TestBridge.WaitUntilAsync(() =>
			{
				_time.Advance(HungInventorEnder.CheckInterval);
				return panel.ReadEndResult(first) is not null;
			});

			return panel.ReadEndResult(first)!;
		}
	}

	[Fact]
	public void OldWithdrawnOrForgedEndRequestDoesNotCount()
	{
		PendingConfirmations model = new(_folder, _time);
		PendingConfirmations panel = new(_folder, _time);
		string token = model.Add("inventor_eval_csharp", arguments: null, releaseYear: 2025, processId: 5, canEnd: true).Token;

		panel.RequestEnd(token, 5);
		Assert.True(panel.WithdrawEnd(token));
		Assert.Null(model.TakeEndRequest());

		panel.RequestEnd(token, 5);
		Assert.Null(panel.TakeEndRequest());
		_time.Advance(PendingConfirmations.EndRequestLifetime + TimeSpan.FromSeconds(1));
		Assert.Null(model.TakeEndRequest());

		string file = Path.GetFileNameWithoutExtension(Assert.Single(Directory.GetFiles(_folder, "*.json")));
		File.WriteAllText(Path.Combine(_folder, file + ".end"), $"{Guid.NewGuid():D}\n5 {_time.GetUtcNow():O}");
		Assert.Null(model.TakeEndRequest());

		panel.RequestEnd(token, 5);
		Assert.Equal((token, 5), model.TakeEndRequest());
		Assert.Null(model.TakeEndRequest());
	}

	/// <summary>
	/// 	A snippet that the user allowed one time can read each file, so no file can help it to make a grant.
	/// </summary>
	[Fact]
	public void RecordDoesNotShowTheTokenAndDoesNotWorkAsAnotherKind()
	{
		PendingConfirmations model = new(_folder, _time);
		PendingConfirmations panel = new(_folder, _time);
		PendingToken pending = model.Add("inventor_eval_csharp", arguments: null, releaseYear: 2025, processId: 5);
		Assert.NotNull(panel.Take(pending.Token, pending.Digest));

		panel.RecordAnswer(pending.Token, "allow");
		panel.RecordNotResponding(pending.Token, 5);
		panel.Approve(pending.Token, "inventor_eval_csharp", arguments: null);
		panel.RequestEnd(pending.Token, 5);
		panel.RecordEndResult(pending.Token, "{}");
		panel.Grant(pending.Token);

		string[] files = Directory.GetFiles(_folder);
		Assert.Equal(6, files.Length);
		Assert.All(files, file => Assert.DoesNotContain(pending.Token, File.ReadAllText(file), StringComparison.OrdinalIgnoreCase));

		string hung = Assert.Single(files, static file => file.EndsWith(".hung", StringComparison.Ordinal));
		File.Copy(hung, Path.ChangeExtension(hung, ".grant"), overwrite: true);
		Assert.False(model.HasGrant("inventor_eval_csharp", PendingConfirmations.WriteKind));
	}

	/// <summary>
	/// 	A confirmed call can work for a long time before it hangs, and "Always allow" can come before the call.
	/// </summary>
	[Fact]
	public void EndRequestOfALongCallReachesTheOwner()
	{
		PendingConfirmations model = new(_folder, _time);
		PendingConfirmations panel = new(_folder, _time);
		PendingToken pending = model.Add("inventor_update", arguments: null, releaseYear: 2025, processId: 5, canEnd: true);
		Assert.NotNull(panel.Take(pending.Token, pending.Digest));
		panel.Grant(pending.Token);
		Assert.True(model.HasGrant("inventor_update", PendingConfirmations.WriteKind));

		_time.Advance(TimeSpan.FromMinutes(70));
		_ = model.Add("inventor_update", arguments: null, releaseYear: 2025, processId: 5);
		panel.RecordNotResponding(pending.Token, 5);
		panel.RequestEnd(pending.Token, 5);

		Assert.True(model.DidNotRespond(5));
		Assert.Equal((pending.Token, 5), model.TakeEndRequest());

		_time.Advance(PendingConfirmations.TokenLifetime);
		model.RemoveExpired();
		Assert.False(model.DidNotRespond(5));
	}

	private static Dictionary<string, JsonElement> StopArguments(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
}
