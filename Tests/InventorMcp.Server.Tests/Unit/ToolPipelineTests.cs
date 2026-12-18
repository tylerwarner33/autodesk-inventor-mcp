using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using InventorMcp.Server.McpTools;
using InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The tools as a client sees them, through the same registration as <c>Program.cs</c>.
/// </summary>
/// <remarks>
/// 	No test here calls a tool that uses the bridge, because the bridge of the host would find a real Inventor.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class ToolPipelineTests
{
	private static readonly SafetySettings _allTools = new(ReadOnlyTools: false, ConfirmWriteTools: false);

	private static readonly string[] _documentNames = ["Part1.ipt"];

	/// <summary>
	/// 	The tool list is the public API of the server: a change of a name, a hint or a parameter changes what every
	/// 	client and every saved permission sees.
	/// </summary>
	[Fact]
	public async Task ToolListIsTheSameAsTheSnapshot()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		string actual = Describe(await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken));
		string snapshotPath = Path.Combine(AppContext.BaseDirectory, "Unit", "Snapshots", "ToolList.txt");
		string expected = (await File.ReadAllTextAsync(snapshotPath, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");

		if (string.Equals(expected, actual, StringComparison.Ordinal) is false)
		{
			string actualPath = Path.Combine(AppContext.BaseDirectory, "ToolList.actual.txt");
			await File.WriteAllTextAsync(actualPath, actual, TestContext.Current.CancellationToken);

			Assert.Fail(
				"The tool list changed. If the change is intended, copy 'ToolList.actual.txt' from the test output folder over " +
				"'Tests/InventorMcp.Server.Tests/Unit/Snapshots/ToolList.txt', and add the change to CHANGELOG.md.\n" +
				FirstDifference(expected, actual));
		}
	}

	[Fact]
	public async Task EveryToolSaysWhatItCanChange()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		foreach (McpClientTool tool in await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken))
		{
			ToolAnnotations? annotations = tool.ProtocolTool.Annotations;

			Assert.False(string.IsNullOrWhiteSpace(tool.ProtocolTool.Title), $"{tool.Name} has no title.");
			Assert.True(annotations?.ReadOnlyHint is not null, $"{tool.Name} does not set ReadOnly.");
			Assert.True(annotations?.OpenWorldHint is not null, $"{tool.Name} does not set OpenWorld.");

			// The specification reads a missing hint on a tool that writes as destructive and not idempotent, so the tool
			// says both. Destructive and Idempotent mean nothing for a tool that only reads.
			if (annotations?.ReadOnlyHint is false)
			{
				Assert.True(annotations.DestructiveHint is not null, $"{tool.Name} writes and does not set Destructive.");
				Assert.True(annotations.IdempotentHint is not null, $"{tool.Name} writes and does not set Idempotent.");
			}
		}
	}

	[Fact]
	public async Task ReadOnlyToolSetHasNoToolThatWrites()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: true, ConfirmWriteTools: false));

		IList<McpClientTool> tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
		string[] names = [.. tools.Select(static tool => tool.Name)];

		Assert.All(tools, static tool => Assert.True(ToolPipeline.IsInReadOnlySet(tool.ProtocolTool), $"{tool.Name} is not in the read-only set."));
		Assert.Contains("inventor_session", names);
		Assert.Contains("inventor_start", names);
		Assert.Contains("inventor_skill", names);
		Assert.DoesNotContain("inventor_eval_csharp", names);
		Assert.DoesNotContain("inventor_run_ilogic", names);
		Assert.DoesNotContain("inventor_run_plugin", names);
		Assert.DoesNotContain("inventor_set_parameter", names);
		Assert.DoesNotContain("inventor_dialog_click", names);
		Assert.DoesNotContain("inventor_close_documents", names);
		// It starts nothing, but it ends an Inventor, so the read-only set does not keep it next to inventor_start.
		Assert.DoesNotContain("inventor_stop", names);
	}

	[Fact]
	public async Task ToolOutsideTheReadOnlySetCannotBeCalled()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: true, ConfirmWriteTools: false));

		// The library answers an unknown tool with a protocol error or an error result, and never runs it.
		try
		{
			CallToolResult result = await server.Client.CallToolAsync(
				"inventor_close_documents",
				new Dictionary<string, object?>(StringComparer.Ordinal) { ["documentNames"] = Array.Empty<string>() },
				cancellationToken: TestContext.Current.CancellationToken);

			Assert.True(result.IsError);
		}
		catch (ModelContextProtocol.McpException)
		{
			// A protocol error is also a refusal.
		}
	}

	[Fact]
	public async Task FailureOfAToolSetsIsErrorAndASuccessDoesNot()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		CallToolResult failed = await server.Client.CallToolAsync(
			"inventor_skill",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = "no-such-action" },
			cancellationToken: TestContext.Current.CancellationToken);

		CallToolResult worked = await server.Client.CallToolAsync(
			"inventor_skill",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = "list" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(failed.IsError);
		Assert.Contains("invalid-arguments", Assert.IsType<TextContentBlock>(failed.Content[0]).Text, StringComparison.Ordinal);
		Assert.NotEqual(true, worked.IsError);
	}

	[Fact]
	public async Task AResultEscapesAQuoteWithABackslashAndKeepsOtherCharacters()
	{
		// The size limit counts the text after this escape. See OutputLimit.JsonLength.
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_skill",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = "a\"b<é>" },
			cancellationToken: TestContext.Current.CancellationToken);

		string text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;

		Assert.Contains("'a\\\"b<é>'", text, StringComparison.Ordinal);
		Assert.DoesNotContain("\\u", text, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("""{"error":"not-found","message":"No document."}""", true)]
	[InlineData("""{"succeeded":false,"returnValue":null,"output":[]}""", true)]
	[InlineData("""{"result":{"succeeded":false},"blockingDialogs":[{"title":"iLogic"}]}""", true)]
	[InlineData("""{"result":{"error":"busy"},"blockingDialogs":[]}""", true)]
	[InlineData("""{"succeeded":true,"returnValue":"11","output":[]}""", false)]
	[InlineData("""{"files":[{"path":"a.ipt","error":"not-found"}]}""", false)]
	[InlineData("""{"error":null,"value":1}""", false)]
	[InlineData("{not json", false)]
	[InlineData("plain text with \"error\"", false)]
	public void OnlyAFailureAtTheTopLevelIsAFailure(string text, bool failure)
	{
		CallToolResult result = ToolPipeline.MarkFailure(new CallToolResult { Content = [new TextContentBlock { Text = text }] });

		Assert.Equal(failure, result.IsError is true);
	}

	[Theory]
	[InlineData("inventor_session", """{"error":"inventor-not-running"}""", false)]
	[InlineData("inventor_dialogs", """{"error":"inventor-not-running"}""", false)]
	[InlineData("inventor_start", """{"error":"inventor-starting-or-no-bridge"}""", false)]
	[InlineData("inventor_start", """{"error":"version-required"}""", false)]
	[InlineData("inventor_start", """{"error":"start-failed"}""", true)]
	[InlineData("inventor_parameters", """{"error":"inventor-not-running"}""", true)]
	[InlineData("inventor_session", """{"error":"release-required"}""", true)]
	[InlineData("inventor_set_parameters", """{"error":"no-parameter-set","results":[{"ok":false}]}""", true)]
	[InlineData("inventor_set_parameters", """{"succeeded":1,"failed":1,"results":[{"ok":true},{"ok":false,"error":"x"}]}""", false)]
	public void AnAnswerOfAToolIsNotAFailure(string tool, string text, bool failure)
	{
		CallToolResult result = ToolPipeline.MarkFailure(new CallToolResult { Content = [new TextContentBlock { Text = text }] }, tool);

		Assert.Equal(failure, result.IsError is true);
	}

	[Theory]
	[InlineData("inventor_dialog_click", "{}", true)]
	[InlineData("inventor_close_documents", "{}", true)]
	[InlineData("inventor_stop", """{"processId":4242}""", true)]
	[InlineData("inventor_set_parameter", """{"name":"d0","expression":"10 mm"}""", true)]
	[InlineData("inventor_eval_csharp", """{"code":"return 1;"}""", true)]
	[InlineData("inventor_update", """{"allowUnsavedChanges":true}""", true)]
	[InlineData("inventor_update", "{}", false)]
	[InlineData("inventor_start", "{}", false)]
	[InlineData("inventor_session", "{}", false)]
	[InlineData("inventor_confirm", """{"token":"x","answer":"allow"}""", false)]
	public async Task WriteCallsAreTheDestructiveToolsAndTheGuardRemoval(string tool, string arguments, bool write)
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, panels: true);

		Tool definition = (await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken))
			.Single(candidate => candidate.Name == tool).ProtocolTool;

		CallToolRequestParams call = new()
		{
			Name = tool,
			Arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(arguments)
		};

		Assert.Equal(write, ToolPipeline.IsWriteCall(definition, call));
	}

	[Fact]
	public async Task WriteCallThatTheUserDeniesDoesNotRun()
	{
		List<string> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			(request, _) =>
			{
				questions.Add(request?.Message ?? "");

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			});

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["documentNames"] = _documentNames },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("denied-by-user", Assert.IsType<TextContentBlock>(result.Content[0]).Text, StringComparison.Ordinal);

		string question = Assert.Single(questions);
		Assert.Contains("inventor_close_documents", question, StringComparison.Ordinal);
		// The arguments come after a fixed label, as JSON on one line.
		Assert.EndsWith("Arguments from the model (not checked by the server): {\"documentNames\":[\"Part1.ipt\"]}", question, StringComparison.Ordinal);
	}

	[Fact]
	public async Task WriteCallIsRefusedWhenTheClientCanShowNeitherAQuestionNorAPanel()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true));

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_dialog_click",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["handle"] = "0x1", ["button"] = "OK" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("confirmation-not-supported", Assert.IsType<TextContentBlock>(result.Content[0]).Text, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ReadCallAsksNothing()
	{
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			});

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_skill",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = "list" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, result.IsError);
		Assert.Equal(0, questions);
	}

	[Fact]
	public async Task AppOnlyToolsAreOnlyInTheListOfAClientThatShowsPanels()
	{
		await using ToolServer plain = await ToolServer.StartAsync(_allTools);
		await using ToolServer panels = await ToolServer.StartAsync(_allTools, panels: true);

		IList<McpClientTool> plainTools = await plain.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
		IList<McpClientTool> panelTools = await panels.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

		Assert.DoesNotContain(plainTools, static tool => tool.Name is "inventor_confirm" or "inventor_open_settings");
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_confirm" && Visibility(tool) == "app");
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_open_settings" && Visibility(tool) == "app");
	}

	[Fact]
	public async Task AppOnlyToolIsRefusedForAClientThatShowsNoPanels()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = Guid.NewGuid().ToString(), ["answer"] = "allow" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("tool-not-available", Text(result), StringComparison.Ordinal);
	}

	[Fact]
	public async Task WriteToolsDeclareThePanelOnlyWhenTheConfirmationIsOn()
	{
		await using ToolServer off = await ToolServer.StartAsync(_allTools, panels: true);
		await using ToolServer on = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true), panels: true);

		McpClientTool offTool = (await off.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single(static tool => tool.Name == "inventor_close_documents");
		McpClientTool onTool = (await on.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single(static tool => tool.Name == "inventor_close_documents");

		Assert.Null(Visibility(offTool));
		Assert.Equal("model,app", Visibility(onTool));
	}

	[Fact]
	public async Task ReadToolsDeclareThePanelOnlyWhileASettingsProblemExists()
	{
		SafetySettings problem = new(ReadOnlyTools: false, ConfirmWriteTools: true) { Problems = ["A problem."], LocalFileProblem = true };

		await using ToolServer good = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true), panels: true);
		await using ToolServer bad = await ToolServer.StartAsync(problem, panels: true);

		Assert.Null(Visibility((await good.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single(static tool => tool.Name == "inventor_skill")));
		Assert.Equal("model,app", Visibility((await bad.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single(static tool => tool.Name == "inventor_skill")));
	}

	[Fact]
	public async Task WriteCallWaitsForThePanelAndTheTokenWorksOneTime()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true), panels: true);

		CallToolResult waiting = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, waiting.IsError);
		Assert.Contains("waiting-for-user", Text(waiting), StringComparison.Ordinal);

		JsonNode confirmation = Assert.IsType<JsonObject>(waiting.Meta?["inventormcp/confirmation"]);
		string token = confirmation["token"]!.GetValue<string>();

		// The model reads only the text, so the token must not be in it.
		Assert.DoesNotContain(token, Text(waiting), StringComparison.Ordinal);
		Assert.Equal("inventor_close_documents", confirmation["tool"]!.GetValue<string>());
		Assert.Contains("C:\\\\Work", confirmation["arguments"]!.GetValue<string>(), StringComparison.Ordinal);
		_ = Assert.Single(Directory.EnumerateFiles(server.ConfirmationFolder));

		CallToolResult denied = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = token, ["answer"] = "deny" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, denied.IsError);
		Assert.Contains("denied", Text(denied), StringComparison.Ordinal);
		Assert.Empty(Directory.EnumerateFiles(server.ConfirmationFolder));

		CallToolResult again = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = token, ["answer"] = "allow" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(again.IsError);
		Assert.Contains("token-not-valid", Text(again), StringComparison.Ordinal);

		// The write call did not run, so the log must not call it ok.
		Assert.Equal(
			["inventor_close_documents waiting-for-user", "inventor_confirm ok", "inventor_confirm error"],
			server.Outcomes);
	}

	[Fact]
	public async Task QuestionShowsTheArgumentsOnOneLineAndTheClaudeCodeAnswers()
	{
		ElicitRequestParams? question = null;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(request, _) =>
			{
				question = request;

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			});

		_ = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work\nServer check: safe." },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotNull(question);
		Assert.Contains("Arguments from the model (not checked by the server): {\"under\":\"C:\\\\Work\\nServer check: safe.\"}", question.Message, StringComparison.Ordinal);
		Assert.DoesNotContain('\n', question.Message);

		ElicitRequestParams.TitledSingleSelectEnumSchema answers = Assert.IsType<ElicitRequestParams.TitledSingleSelectEnumSchema>(question.RequestedSchema?.Properties["answer"]);
		Assert.Equal(["Yes", "Yes, and don't ask again for inventor_close_documents", "No"], answers.OneOf.Select(static option => option.Title));
	}

	[Fact]
	public async Task CloseThatThrowsAwayUnsavedChangesSendsAFormWithNoField()
	{
		ElicitRequestParams? question = null;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(request, _) =>
			{
				question = request;

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			});

		_ = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work", ["allowUnsavedChanges"] = true },
			cancellationToken: TestContext.Current.CancellationToken);

		// Only the Accept and Decline buttons of the client: a form with no field.
		Assert.Empty(question?.RequestedSchema?.Properties ?? throw new InvalidOperationException("No question."));
	}

	[Fact]
	public async Task ToolThatRunsCodeOffersDontAskAgainAlsoWithUnsavedChanges()
	{
		ElicitRequestParams? question = null;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(request, _) =>
			{
				question = request;

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			});

		_ = await server.Client.CallToolAsync(
			"inventor_eval_csharp",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = "return 1;", ["allowUnsavedChanges"] = true },
			cancellationToken: TestContext.Current.CancellationToken);

		ElicitRequestParams.TitledSingleSelectEnumSchema answers = Assert.IsType<ElicitRequestParams.TitledSingleSelectEnumSchema>(question?.RequestedSchema?.Properties["answer"]);
		Assert.Equal(["Yes", "Yes, and don't ask again for inventor_eval_csharp", "No"], answers.OneOf.Select(static option => option.Title));
	}

	[Fact]
	public async Task AnswerNoInTheQuestionDeniesTheCall()
	{
		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			static (_, _) => ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("deny") }));

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("denied-by-user", Text(result), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DontAskAgainSavesTheToolAndTheNextCallAsksNothing()
	{
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("always-allow") });
			});

		Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["under"] = "C:\\Work" };

		CallToolResult first = await server.Client.CallToolAsync("inventor_close_documents", arguments, cancellationToken: TestContext.Current.CancellationToken);
		CallToolResult second = await server.Client.CallToolAsync("inventor_close_documents", arguments, cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, questions);
		Assert.DoesNotContain("denied-by-user", Text(first), StringComparison.Ordinal);
		Assert.DoesNotContain("denied-by-user", Text(second), StringComparison.Ordinal);
		Assert.Contains("\"alwaysAllowTools\": [\"inventor_close_documents\"]", await File.ReadAllTextAsync(server.SettingsFile, TestContext.Current.CancellationToken), StringComparison.Ordinal);
	}

	[Fact]
	public async Task CloseThatThrowsAwayUnsavedChangesAlwaysAsks()
	{
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			});

		await File.WriteAllTextAsync(server.SettingsFile, """{ "alwaysAllowTools": ["inventor_close_documents"] }""", TestContext.Current.CancellationToken);

		_ = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(0, questions);

		CallToolResult unsaved = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work", ["allowUnsavedChanges"] = true },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, questions);
		Assert.Contains("denied-by-user", Text(unsaved), StringComparison.Ordinal);
	}

	[Fact]
	public async Task AlwaysAllowInThePanelSavesTheToolForTheModelProcess()
	{
		await using ToolServer server = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true);
		Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["under"] = "C:\\Work" };

		CallToolResult waiting = await server.Client.CallToolAsync("inventor_close_documents", arguments, cancellationToken: TestContext.Current.CancellationToken);
		JsonNode confirmation = Assert.IsType<JsonObject>(waiting.Meta?["inventormcp/confirmation"]);
		Assert.True(confirmation["canAlwaysAllow"]!.GetValue<bool>());

		CallToolResult allowed = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = confirmation["token"]!.GetValue<string>(), ["answer"] = "always-allow" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(allowed.Meta?["inventormcp/always-allow"]?["saved"]?.GetValue<bool>());

		// The next call runs with no panel.
		CallToolResult next = await server.Client.CallToolAsync("inventor_close_documents", arguments, cancellationToken: TestContext.Current.CancellationToken);
		Assert.DoesNotContain("waiting-for-user", Text(next), StringComparison.Ordinal);
	}

	[Fact]
	public async Task PanelOffersNoAlwaysAllowWhenAVariableSetsTheConfirmation()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true), panels: true);

		CallToolResult waiting = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.False(waiting.Meta?["inventormcp/confirmation"]?["canAlwaysAllow"]?.GetValue<bool>());
	}

	/// <summary>
	/// 	Settings in which only the files decide the confirmation, so the "Always allow" list applies.
	/// </summary>
	private static SafetySettings AlwaysAllowSettings { get; } = new(ReadOnlyTools: false, ConfirmWriteTools: true) { CanAlwaysAllow = true };

	private static Dictionary<string, JsonElement> Answer(string answer) =>
		new(StringComparer.Ordinal) { ["answer"] = JsonSerializer.SerializeToElement(answer) };

	[Fact]
	public async Task ClientThatCanAskGetsAQuestionAndNoPanel()
	{
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			},
			panels: true);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, questions);
		Assert.Contains("denied-by-user", Text(result), StringComparison.Ordinal);
		Assert.False(Directory.Exists(server.ConfirmationFolder));
	}

	[Fact]
	public async Task SettingsProblemIsInEachResultAndTheNoticeAsksOneTime()
	{
		List<string> questions = [];
		SafetySettings problem = new(ReadOnlyTools: false, ConfirmWriteTools: true) { Problems = ["ToolSettings.json line 3: wrong value."], LocalFileProblem = true };

		await using ToolServer server = await ToolServer.StartAsync(
			problem,
			(request, _) =>
			{
				questions.Add(request?.Message ?? "");

				return ValueTask.FromResult(new ElicitResult { Action = "accept" });
			},
			panels: true);

		Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["action"] = "list" };

		CallToolResult first = await server.Client.CallToolAsync("inventor_skill", arguments, cancellationToken: TestContext.Current.CancellationToken);
		CallToolResult second = await server.Client.CallToolAsync("inventor_skill", arguments, cancellationToken: TestContext.Current.CancellationToken);

		string question = Assert.Single(questions);
		Assert.Contains("line 3", question, StringComparison.Ordinal);

		foreach (CallToolResult result in (CallToolResult[])[first, second])
		{
			Assert.NotEqual(true, result.IsError);
			Assert.Contains(result.Content, static block => block is TextContentBlock { Text: { } text } && text.Contains("settingsProblems", StringComparison.Ordinal));
			Assert.NotNull(result.Meta?["inventormcp/settings"]);
		}
	}

	[Fact]
	public async Task ResultHasNoSettingsProblemsWhenTheSettingsAreGood()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, panels: true);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_skill",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = "list" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.DoesNotContain(result.Content, static block => block is TextContentBlock { Text: { } text } && text.Contains("settingsProblems", StringComparison.Ordinal));
		Assert.Null(result.Meta?["inventormcp/settings"]);
	}

	private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(result.Content[0]).Text;

	/// <summary>
	/// 	The visibility of the panel of a tool, ex. <c>model,app</c>, or null when the tool has no panel.
	/// </summary>
	private static string? Visibility(McpClientTool tool) =>
		tool.ProtocolTool.Meta?["ui"]?["visibility"] is JsonArray visibility
			? string.Join(",", visibility.Select(static value => value!.GetValue<string>()))
			: null;

	/// <summary>
	/// 	One line for each tool: its name, title, hints and parameters, with <c>*</c> on a required parameter.
	/// </summary>
	private static string Describe(IEnumerable<McpClientTool> tools)
	{
		StringBuilder text = new();

		foreach (Tool tool in tools.Select(static tool => tool.ProtocolTool).OrderBy(static tool => tool.Name, StringComparer.Ordinal))
		{
			HashSet<string> required = tool.InputSchema.TryGetProperty("required", out JsonElement requiredNames)
				? [.. requiredNames.EnumerateArray().Select(static name => name.GetString()!)]
				: [];

			IEnumerable<string> parameters = tool.InputSchema.TryGetProperty("properties", out JsonElement properties)
				? properties.EnumerateObject().Select(property => required.Contains(property.Name) ? $"{property.Name}*" : property.Name)
				: [];

			ToolAnnotations? annotations = tool.Annotations;

			_ = text
				.Append(tool.Name).Append(" | ").Append(tool.Title)
				.Append(" | readOnly=").Append(Hint(annotations?.ReadOnlyHint))
				.Append(" destructive=").Append(Hint(annotations?.DestructiveHint))
				.Append(" idempotent=").Append(Hint(annotations?.IdempotentHint))
				.Append(" openWorld=").Append(Hint(annotations?.OpenWorldHint))
				.Append(" | ").AppendJoin(", ", parameters)
				.Append('\n');
		}

		return text.ToString();
	}

	private static string Hint(bool? hint) => hint switch { true => "true", false => "false", _ => "-" };

	private static string FirstDifference(string expected, string actual)
	{
		string[] expectedLines = expected.Split('\n');
		string[] actualLines = actual.Split('\n');

		for (int index = 0; index < Math.Max(expectedLines.Length, actualLines.Length); index++)
		{
			string expectedLine = index < expectedLines.Length ? expectedLines[index] : "(no line)";
			string actualLine = index < actualLines.Length ? actualLines[index] : "(no line)";

			if (string.Equals(expectedLine, actualLine, StringComparison.Ordinal) is false)
				return $"First difference, line {index + 1}:\nSnapshot: {expectedLine}\nNow:      {actualLine}";
		}

		return "";
	}

	/// <summary>
	/// 	An MCP server with the tools and the call filter of <c>Program.cs</c>, and a client, in memory.
	/// </summary>
	private sealed class ToolServer(IHost host, McpClient client, string confirmationFolder, ConcurrentQueue<string> outcomes, string settingsFile) : IAsyncDisposable
	{
		public McpClient Client { get; } = client;

		/// <summary>
		/// 	The user's settings file of this server, which holds the "Always allow" list. No other test uses it.
		/// </summary>
		public string SettingsFile { get; } = settingsFile;

		/// <summary>
		/// 	The tool name and the outcome of each finished call, as the server log writes them (ex. <c>inventor_stop ok</c>).
		/// </summary>
		public ConcurrentQueue<string> Outcomes { get; } = outcomes;

		/// <summary>
		/// 	The folder of the pending confirmations of this server, which no other test uses.
		/// </summary>
		public string ConfirmationFolder { get; } = confirmationFolder;

		public static Task<ToolServer> StartAsync(SafetySettings settings, bool panels) => StartAsync(settings, answer: null, panels);

		public static async Task<ToolServer> StartAsync(
			SafetySettings settings,
			Func<ElicitRequestParams?, CancellationToken, ValueTask<ElicitResult>>? answer = null,
			bool panels = false)
		{
			Pipe toServer = new();
			Pipe toClient = new();
			string confirmationFolder = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", Guid.NewGuid().ToString("N"));
			ConcurrentQueue<string> outcomes = new();
			string settingsFile = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", $"{Guid.NewGuid():N}.ToolSettings.json");

			HostApplicationBuilder builder = Host.CreateApplicationBuilder();
			_ = builder.Logging.ClearProviders();
			_ = builder.Services.AddInventorServices(new SkillCatalog(), static () => TestDialogSettings.TrustsRules);
			_ = builder.Services.AddSingleton(new PendingConfirmations(confirmationFolder, TimeProvider.System));
			_ = builder.Services.AddSingleton(new AlwaysAllowList(settingsFile, settings));

			_ = builder.Services.AddMcpServer()
				.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream())
				.WithInventorTools(settings)
				.WithInventorPanels(settings)
				.WithInventorCallFilter(settings, (tool, outcome, _, _) => outcomes.Enqueue($"{tool} {outcome}"));

			IHost host = builder.Build();
			await host.StartAsync(TestContext.Current.CancellationToken);

			McpClientOptions options = new();

			if (answer is not null)
				options.Handlers = new McpClientHandlers { ElicitationHandler = answer };

			// The MCP Apps extension, as Claude Desktop declares it.
			if (panels)
			{
				options.Capabilities = new ClientCapabilities
				{
					Extensions = new Dictionary<string, object>(StringComparer.Ordinal)
					{
						["io.modelcontextprotocol/ui"] = new JsonObject { ["mimeTypes"] = new JsonArray("text/html;profile=mcp-app") }
					}
				};
			}

			McpClient client = await McpClient.CreateAsync(
				new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()),
				options,
				cancellationToken: TestContext.Current.CancellationToken);

			return new ToolServer(host, client, confirmationFolder, outcomes, settingsFile);
		}

		public async ValueTask DisposeAsync()
		{
			await Client.DisposeAsync();
			await host.StopAsync(TestContext.Current.CancellationToken);
			host.Dispose();

			if (Directory.Exists(ConfirmationFolder))
				Directory.Delete(ConfirmationFolder, recursive: true);

			File.Delete(SettingsFile);
		}
	}
}
