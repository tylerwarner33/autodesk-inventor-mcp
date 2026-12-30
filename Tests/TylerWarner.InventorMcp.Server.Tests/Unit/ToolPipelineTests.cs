using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Contracts.Models;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The tools as a client sees them, through the same registration as <c>Program.cs</c>.
/// </summary>
/// <remarks>
/// 	The host looks for pipes with a test prefix and sees a fake release, so no test finds or starts a real Inventor.
/// </remarks>
[Trait("Level", "Unit")]
[Collection(InventorLauncherTests.HiddenStartCollection)]
public sealed class ToolPipelineTests
{
	private static readonly SafetySettings _allTools = new(ReadOnlyTools: false, ConfirmWriteTools: false);

	private const string TestFolder = @"C:\Work\Test";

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
				"'Tests/TylerWarner.InventorMcp.Server.Tests/Unit/Snapshots/ToolList.txt', and add the change to CHANGELOG.md.\n" +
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
				new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = TestFolder },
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
	[InlineData("inventor_update", "{}", true)]
	[InlineData("inventor_start", "{}", false)]
	[InlineData("inventor_session", "{}", false)]
	[InlineData("inventor_confirm", """{"token":"x","answer":"allow","digest":"y"}""", false)]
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
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = TestFolder },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("denied-by-user", Assert.IsType<TextContentBlock>(result.Content[0]).Text, StringComparison.Ordinal);

		string question = Assert.Single(questions);
		Assert.Contains("inventor_close_documents", question, StringComparison.Ordinal);
		// The arguments come after a fixed label, as JSON on one line.
		Assert.EndsWith("Arguments from the model (not checked by the server): {\"under\":\"C:\\\\Work\\\\Test\"}", question, StringComparison.Ordinal);
	}

	[Fact]
	public async Task WriteCallWithARequiredArgumentMissingIsRefusedWithNoQuestion()
	{
		List<string> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			(request, _) =>
			{
				questions.Add(request?.Message ?? "");

				return ValueTask.FromResult(new ElicitResult { Action = "accept" });
			});

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_set_parameter",
			new Dictionary<string, object?>(StringComparer.Ordinal),
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		string text = Assert.IsType<TextContentBlock>(result.Content[0]).Text;
		Assert.Contains("invalid-arguments", text, StringComparison.Ordinal);
		Assert.Contains("name, expression", text, StringComparison.Ordinal);
		Assert.Empty(questions);
	}

	[Fact]
	public async Task WriteCallWithARequiredArgumentMissingGetsNoPanel()
	{
		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			panels: true);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_set_parameter",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["expression"] = "20 mm" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("invalid-arguments", Assert.IsType<TextContentBlock>(result.Content[0]).Text, StringComparison.Ordinal);
		Assert.Null(result.Meta?[ConfirmationPanel.ConfirmationKey]);
		Assert.Empty(Directory.Exists(server.ConfirmationFolder) ? Directory.GetFiles(server.ConfirmationFolder) : []);
	}

	/// <summary>
	/// 	With no Inventor, a write call gives the error of the tool, with no question and no panel.
	/// </summary>
	[Theory]
	[InlineData(false, "inventor_set_property", "setName", "name", "value")]
	[InlineData(true, "inventor_set_property", "setName", "name", "value")]
	[InlineData(false, "inventor_eval_csharp", "code")]
	[InlineData(true, "inventor_eval_csharp", "code")]
	public async Task WriteCallWithNoInventorIsRefusedWithNoQuestion(bool panels, string tool, params string[] argumentNames)
	{
		int questions = 0;
		Dictionary<string, object?> arguments = argumentNames.ToDictionary(static name => name, static _ => (object?)"1", StringComparer.Ordinal);

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			panels
				? null
				: (_, _) =>
				{
					questions++;

					return ValueTask.FromResult(new ElicitResult { Action = "accept" });
				},
			panels,
			inventorRuns: false);
		await using ToolServer noConfirmation = await ToolServer.StartAsync(_allTools);

		CallToolResult result = await server.Client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
		CallToolResult ofTheTool = await noConfirmation.Client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains(BridgeErrorCodes.NotRunning, Text(result), StringComparison.Ordinal);
		// The model sees the same as after "Allow once".
		Assert.Equal(Text(ofTheTool), Text(result));
		Assert.Equal(0, questions);
		Assert.Null(result.Meta?[ConfirmationPanel.ConfirmationKey]);
		Assert.Empty(Directory.Exists(server.ConfirmationFolder) ? Directory.GetFiles(server.ConfirmationFolder) : []);
	}

	/// <summary>
	/// 	A tool that works without the bridge asks also with no Inventor.
	/// </summary>
	[Theory]
	[InlineData("inventor_dialog_click", """{"handle":"0x1","title":"Test Dialog","button":"OK"}""")]
	[InlineData("inventor_test_copy", """{"sources":["C:\\Work\\Test.ipt"],"target":"C:\\Work\\Copy"}""")]
	[InlineData("inventor_stop", """{"processId":1}""")]
	public async Task ToolThatWorksWithoutTheBridgeAsksWithNoInventor(string tool, string arguments)
	{
		List<string> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			(request, _) =>
			{
				questions.Add(request?.Message ?? "");

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			},
			inventorRuns: false);

		CallToolResult result = await server.Client.CallToolAsync(
			tool,
			JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments),
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("denied-by-user", Text(result), StringComparison.Ordinal);
		Assert.Contains(tool, Assert.Single(questions), StringComparison.Ordinal);
	}

	/// <summary>
	/// 	The end of an Inventor by force loses unsaved changes, so no setting removes its question.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task EndByForceAlwaysAsks(bool confirmWriteTools)
	{
		List<ElicitRequestParams> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: confirmWriteTools) { CanAlwaysAllow = true, AlwaysAllowTools = ["inventor_stop"] },
			(request, _) =>
			{
				questions.Add(request!);

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			},
			inventorRuns: false);
		_ = Directory.CreateDirectory(Path.GetDirectoryName(server.SettingsFile)!);
		await File.WriteAllTextAsync(server.SettingsFile, "{ \"alwaysAllowTools\": [\"inventor_stop\"] }", TestContext.Current.CancellationToken);

		CallToolResult normal = await StopAsync(server, endNotResponding: false);
		Assert.Empty(questions);
		Assert.Contains("not-started-here", Text(normal), StringComparison.Ordinal);

		CallToolResult forced = await StopAsync(server, endNotResponding: true);
		ElicitRequestParams question = Assert.Single(questions);
		Assert.Contains("unsaved changes are lost", question.Message, StringComparison.Ordinal);
		// No answer for each later call.
		Assert.Empty(question.RequestedSchema!.Properties);
		Assert.Contains("denied-by-user", Text(forced), StringComparison.Ordinal);
	}

	/// <summary>
	/// 	Claude Desktop runs the answer of the panel in a second server process, which did not start the Inventor. So the
	/// 	panel only allows the call, and the process of the model runs it, one time and with the same arguments.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task StopRunsInTheModelProcessAfterTheAnswerInThePanel(bool endNotResponding)
	{
		// The end by force asks also with the confirmation off.
		SafetySettings settings = new(ReadOnlyTools: false, ConfirmWriteTools: endNotResponding is false);
		await using ToolServer model = await ToolServer.StartAsync(settings, panels: true, inventorRuns: false);
		await using ToolServer panel = await ToolServer.StartAsync(settings, panels: true, confirmationFolder: model.ConfirmationFolder, settingsFile: model.SettingsFile, inventorRuns: false);

		McpClientTool stop = (await model.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single(static tool => tool.Name == "inventor_stop");
		Assert.Equal("ui://inventor-mcp/panel.html", PanelUri(stop));

		JsonNode question = (await StopAsync(model, endNotResponding)).Meta![ConfirmationPanel.ConfirmationKey]!;
		Assert.Equal(endNotResponding, question["endsByForce"]!.GetValue<bool>());
		Assert.True(question["runsAgain"]!.GetValue<bool>());
		Assert.False(question["canAlwaysAllow"]!.GetValue<bool>());

		// No answer yet, so the model gets the question again.
		Assert.Contains("waiting-for-user", Text(await StopAsync(model, endNotResponding)), StringComparison.Ordinal);

		CallToolResult allowed = await AnswerAsync(panel, question, "allow");
		Assert.NotEqual(true, allowed.IsError);
		Assert.Contains("did not run yet", Text(allowed), StringComparison.Ordinal);

		// A page that Claude Desktop built again learns the end, and only one page tells the model.
		Assert.False((await ReadStateAsync(panel, question, claimMessage: false))["messageClaimed"]!.GetValue<bool>());
		JsonNode state = await ReadStateAsync(panel, question, claimMessage: true);
		Assert.True(state["ended"]!.GetValue<bool>());
		Assert.False(state["failed"]!.GetValue<bool>());
		Assert.Null(state["runningSeconds"]);
		Assert.True(state["messageClaimed"]!.GetValue<bool>());
		Assert.False((await ReadStateAsync(panel, question, claimMessage: true))["messageClaimed"]!.GetValue<bool>());

		// The approval is for the arguments that the user saw. The panel process cannot use it.
		Assert.Contains("waiting-for-user", Text(await StopAsync(model, endNotResponding, processId: 2)), StringComparison.Ordinal);
		Assert.Contains("waiting-for-user", Text(await StopAsync(panel, endNotResponding)), StringComparison.Ordinal);

		// The tool runs: no Inventor has the id 1.
		Assert.Contains("not-started-here", Text(await StopAsync(model, endNotResponding)), StringComparison.Ordinal);
		Assert.Contains("waiting-for-user", Text(await StopAsync(model, endNotResponding)), StringComparison.Ordinal);
	}

	[Fact]
	public async Task StopThatTheUserDeniedInThePanelDoesNotRun()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, panels: true);

		JsonNode question = (await StopAsync(server, endNotResponding: true)).Meta![ConfirmationPanel.ConfirmationKey]!;
		Assert.Contains("denied", Text(await AnswerAsync(server, question, "deny")), StringComparison.Ordinal);

		Assert.Contains("waiting-for-user", Text(await StopAsync(server, endNotResponding: true)), StringComparison.Ordinal);
	}

	/// <summary>
	/// 	The page of the panel hides "Always Allow" for the end by force. A changed page must not get it.
	/// </summary>
	[Fact]
	public async Task EndByForceIsNeverSavedAsAlwaysAllow()
	{
		await using ToolServer server = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true);

		JsonNode question = (await StopAsync(server, endNotResponding: true)).Meta![ConfirmationPanel.ConfirmationKey]!;
		_ = await AnswerAsync(server, question, "always-allow");

		Assert.False(File.Exists(server.SettingsFile));
	}

	private static async Task<JsonNode> ReadStateAsync(ToolServer server, JsonNode question, bool claimMessage)
	{
		CallToolResult result = await server.Client.CallToolAsync(
			ConfirmationPanel.QuestionStateTool,
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = question["token"]!.GetValue<string>(), ["claimMessage"] = claimMessage },
			cancellationToken: TestContext.Current.CancellationToken);

		return result.Meta![ConfirmationPanel.QuestionStateKey]!;
	}

	private static async Task<CallToolResult> AnswerAsync(ToolServer server, JsonNode question, string answer) =>
		await server.Client.CallToolAsync(
			ConfirmationPanel.ConfirmTool,
			new Dictionary<string, object?>(StringComparer.Ordinal)
			{
				["token"] = question["token"]!.GetValue<string>(),
				["digest"] = question["digest"]!.GetValue<string>(),
				["answer"] = answer
			},
			cancellationToken: TestContext.Current.CancellationToken);

	[Fact]
	public async Task EndByForceIsRefusedWhenTheClientCannotAsk()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		CallToolResult result = await StopAsync(server, endNotResponding: true);

		Assert.True(result.IsError);
		Assert.Contains("confirmation-not-supported", Text(result), StringComparison.Ordinal);
		Assert.Contains("Task Manager", Text(result), StringComparison.Ordinal);
		Assert.Null(result.Meta?[ConfirmationPanel.ConfirmationKey]);
	}

	private static async Task<CallToolResult> StopAsync(ToolServer server, bool endNotResponding, int processId = 1) =>
		await server.Client.CallToolAsync(
			"inventor_stop",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["processId"] = processId, ["endNotResponding"] = endNotResponding },
			cancellationToken: TestContext.Current.CancellationToken);

	[Fact]
	public async Task WriteCallIsRefusedWhenTheClientCanShowNeitherAQuestionNorAPanel()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true));

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_dialog_click",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["handle"] = "0x1", ["title"] = "Test Dialog", ["button"] = "OK" },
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

		Assert.DoesNotContain(plainTools, static tool => tool.Name is "inventor_confirm" or "inventor_open_settings" or "inventor_question_state");
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_confirm" && Visibility(tool) == "app");
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_open_settings" && Visibility(tool) == "app");
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_question_state" && Visibility(tool) == "app");
	}

	[Fact]
	public async Task TheViewerToolsAreOnlyInTheListOfAClientThatShowsPanelsAndOpenTheViewer()
	{
		await using ToolServer plain = await ToolServer.StartAsync(_allTools);
		await using ToolServer panels = await ToolServer.StartAsync(_allTools, panels: true);

		IList<McpClientTool> plainTools = await plain.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
		IList<McpClientTool> panelTools = await panels.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

		Assert.DoesNotContain(plainTools, static tool => tool.Name.StartsWith("inventor_view", StringComparison.Ordinal));
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_view" && Visibility(tool) == "model,app" && PanelUri(tool) == ModelViewer.ResourceUri);
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_view_export" && Visibility(tool) == "app" && PanelUri(tool) == ModelViewer.ResourceUri);
		Assert.Contains(panelTools, static tool => tool.Name == "inventor_view_file" && Visibility(tool) == "app" && PanelUri(tool) == ModelViewer.ResourceUri);
	}

	[Fact]
	public async Task TheReadOnlyToolSetKeepsTheViewer()
	{
		await using ToolServer panels = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: true, ConfirmWriteTools: false), panels: true);

		IList<McpClientTool> tools = await panels.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains(tools, static tool => tool.Name == "inventor_view");
		Assert.Contains(tools, static tool => tool.Name == "inventor_view_export");
		Assert.Contains(tools, static tool => tool.Name == "inventor_view_file");
	}

	[Fact]
	public async Task TheViewerLoadsThePinnedViewerOnlyFromAutodesk()
	{
		await using ToolServer panels = await ToolServer.StartAsync(_allTools, panels: true);

		ReadResourceResult resource = await panels.Client.ReadResourceAsync(ModelViewer.ResourceUri, cancellationToken: TestContext.Current.CancellationToken);
		TextResourceContents viewer = Assert.IsType<TextResourceContents>(Assert.Single(resource.Contents));
		JsonNode? csp = viewer.Meta?["ui"]?["csp"];

		Assert.Contains("7.133.0", viewer.Text, StringComparison.Ordinal);
		Assert.DoesNotContain("viewers/7.*", viewer.Text, StringComparison.Ordinal);
		Assert.Contains("viewer3D-v8.min.js", viewer.Text, StringComparison.Ordinal);
		Assert.Equal(
			["https://cdn.derivative.autodesk.com", "https://developer.api.autodesk.com", "https://fonts.autodesk.com"],
			csp?["resourceDomains"]?.AsArray().Select(static domain => domain!.GetValue<string>()).Order(StringComparer.Ordinal));
		Assert.Equal(
			csp?["resourceDomains"]?.ToJsonString(),
			csp?["connectDomains"]?.ToJsonString());
	}

	[Fact]
	public async Task AppOnlyToolIsRefusedForAClientThatShowsNoPanels()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = Guid.NewGuid().ToString(), ["answer"] = "allow", ["digest"] = "x" },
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
		// Only the model calls a write tool. The panel calls inventor_confirm, never the write tool itself.
		Assert.Equal("model", Visibility(onTool));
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
		string digest = confirmation["digest"]!.GetValue<string>();

		// The model reads only the text, so the token and the digest must not be in it.
		Assert.DoesNotContain(token, Text(waiting), StringComparison.Ordinal);
		Assert.DoesNotContain(digest, Text(waiting), StringComparison.Ordinal);
		Assert.Equal("inventor_close_documents", confirmation["tool"]!.GetValue<string>());
		Assert.False(confirmation["discardsUnsavedChanges"]!.GetValue<bool>());
		Assert.Contains("C:\\\\Work", confirmation["arguments"]!.GetValue<string>(), StringComparison.Ordinal);

		// The file name is the hash of the token, so a program that lists the folder does not learn a token.
		string file = Assert.Single(Directory.EnumerateFiles(server.ConfirmationFolder));
		Assert.DoesNotContain(token, Path.GetFileName(file), StringComparison.Ordinal);
		Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), Path.GetFileName(file), StringComparison.Ordinal);

		CallToolResult denied = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = token, ["answer"] = "deny", ["digest"] = digest },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, denied.IsError);
		Assert.Contains("denied", Text(denied), StringComparison.Ordinal);
		Assert.Equal(".answer", Path.GetExtension(Assert.Single(Directory.EnumerateFiles(server.ConfirmationFolder))));

		CallToolResult again = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = token, ["answer"] = "allow", ["digest"] = digest },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(again.IsError);
		Assert.Contains("token-not-valid", Text(again), StringComparison.Ordinal);

		// The write call did not run, so the log must not call it ok.
		Assert.Equal(
			["inventor_close_documents waiting-for-user", "inventor_confirm ok", "inventor_confirm error"],
			server.Outcomes);

		// A panel that shows again after the user comes back to the chat learns the answer.
		await AssertQuestionStateAsync(server, token, waiting: false, "deny", saved: false);
	}

	private static async Task AssertQuestionStateAsync(ToolServer server, string token, bool waiting, string? answer, bool saved)
	{
		CallToolResult result = await server.Client.CallToolAsync(
			ConfirmationPanel.QuestionStateTool,
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = token },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, result.IsError);
		JsonNode state = Assert.IsType<JsonObject>(result.Meta?[ConfirmationPanel.QuestionStateKey]);
		Assert.Equal(waiting, state["waiting"]!.GetValue<bool>());
		Assert.Equal(answer, state["answer"]?.GetValue<string>());
		Assert.Equal(saved, state["saved"]!.GetValue<bool>());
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

		// The entry is in the file at start, so this process trusts it.
		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings with { AlwaysAllowTools = ["inventor_close_documents"] },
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
		// Two server processes of Claude Desktop: the one of the model, and the one of the panel. They share the folder of
		// the pending calls and the settings file, and nothing else.
		await using ToolServer model = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true);
		await using ToolServer panel = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true, confirmationFolder: model.ConfirmationFolder, settingsFile: model.SettingsFile);
		Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["under"] = "C:\\Work" };

		CallToolResult waiting = await model.Client.CallToolAsync("inventor_close_documents", arguments, cancellationToken: TestContext.Current.CancellationToken);
		JsonNode confirmation = Assert.IsType<JsonObject>(waiting.Meta?["inventormcp/confirmation"]);
		Assert.True(confirmation["canAlwaysAllow"]!.GetValue<bool>());
		Assert.Contains("clicks Allow Once or Always Allow,", Text(waiting), StringComparison.Ordinal);

		CallToolResult allowed = await panel.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal)
			{
				["token"] = confirmation["token"]!.GetValue<string>(),
				["answer"] = "always-allow",
				["digest"] = confirmation["digest"]!.GetValue<string>()
			},
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(allowed.Meta?["inventormcp/always-allow"]?["saved"]?.GetValue<bool>());
		Assert.Contains("\"alwaysAllowTools\": [\"inventor_close_documents\"]", await File.ReadAllTextAsync(model.SettingsFile, TestContext.Current.CancellationToken), StringComparison.Ordinal);

		// The model process did not write the entry. It trusts it because of the grant of the panel for its own token.
		CallToolResult next = await model.Client.CallToolAsync("inventor_close_documents", arguments, cancellationToken: TestContext.Current.CancellationToken);
		Assert.DoesNotContain("waiting-for-user", Text(next), StringComparison.Ordinal);
	}

	[Fact]
	public async Task EntryThatAHandEditAddsWhileTheServerRunsStillAsks()
	{
		await using ToolServer server = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true);
		Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["under"] = "C:\\Work" };

		// A snippet that the user allowed runs as the user, and it edits the file.
		await File.WriteAllTextAsync(server.SettingsFile, """{ "alwaysAllowTools": ["inventor_close_documents"] }""", TestContext.Current.CancellationToken);

		CallToolResult result = await server.Client.CallToolAsync("inventor_close_documents", arguments, cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("waiting-for-user", Text(result), StringComparison.Ordinal);
	}

	[Fact]
	public async Task AnswerOfThePanelWithAnotherDigestDoesNotRunTheCall()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true), panels: true);

		CallToolResult waiting = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		JsonNode confirmation = Assert.IsType<JsonObject>(waiting.Meta?["inventormcp/confirmation"]);

		CallToolResult wrong = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal)
			{
				["token"] = confirmation["token"]!.GetValue<string>(),
				["answer"] = "allow",
				["digest"] = new string('0', 64)
			},
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(wrong.IsError);
		Assert.Contains("token-not-valid", Text(wrong), StringComparison.Ordinal);
		Assert.Empty(Directory.EnumerateFiles(server.ConfirmationFolder));
	}

	[Fact]
	public async Task OnlyACallWithAProgressTokenGetsProgress()
	{
		McpServerTool tool = McpServerTool.Create(
			async (CancellationToken cancellationToken) =>
				CallProgress.Current is { } progress ? (await progress.ReportAsync("Waiting behind session.", cancellationToken)).ToString() : "no token",
			new McpServerToolCreateOptions { Name = "inventor_documents", Title = "List open documents", ReadOnly = true, Destructive = false });

		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: false), replace: tool);
		ConcurrentQueue<string?> messages = new();

		// The client removes the handler of a call's progress when the response comes, and it can handle the
		// notification after the response, so that handler loses it. This handler stays until the end of the test.
		await using IAsyncDisposable handler = server.Client.RegisterNotificationHandler(
			NotificationMethods.ProgressNotification,
			(notification, _) =>
			{
				messages.Enqueue(notification.Params?.Deserialize<ProgressNotificationParams>(McpJsonUtilities.DefaultOptions)?.Progress.Message);
				return ValueTask.CompletedTask;
			});

		CallToolResult without = await server.Client.CallToolAsync("inventor_documents", cancellationToken: TestContext.Current.CancellationToken);
		CallToolResult with = await server.Client.CallToolAsync(
			"inventor_documents",
			progress: new IgnoredProgress(),
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal("no token", Text(without));
		Assert.Equal("True", Text(with));
		await TestBridge.WaitUntilAsync(() => messages.IsEmpty is false);
		Assert.Equal("Waiting behind session.", Assert.Single(messages));
	}

	// Only gives the call a progress token. The notification handler of the test reads the messages.
	private sealed class IgnoredProgress : IProgress<ProgressNotificationValue>
	{
		public void Report(ProgressNotificationValue value)
		{
		}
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
		Assert.Contains("clicks Allow Once,", Text(waiting), StringComparison.Ordinal);
	}

	/// <summary>
	/// 	Acts as <c>inventor_close_documents</c> and counts the runs, so a test can show that a refused call did not run.
	/// </summary>
	private sealed class CountingCloseTool
	{
		public int Runs { get; private set; }

		public string? LastUnder { get; private set; }

		public bool LastFlag { get; private set; }

		public McpServerTool Tool { get; }

		public CountingCloseTool() =>
			Tool = McpServerTool.Create(
				(string under, bool allowUnsavedChanges = false) =>
				{
					Runs++;
					LastUnder = under;
					LastFlag = allowUnsavedChanges;

					return """{"closed":0}""";
				},
				new McpServerToolCreateOptions { Name = "inventor_close_documents", Title = "Close documents", Destructive = true });
	}

	private static Dictionary<string, object?> LongArguments() =>
		new(StringComparer.Ordinal) { ["under"] = new string('a', ToolPipeline.ConfirmableArgumentsLimit + 1) };

	[Fact]
	public async Task CallWithTooLongArgumentsIsRefusedForAClientThatAsksAndNothingRuns()
	{
		CountingCloseTool tool = new();
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("allow") });
			},
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync("inventor_close_documents", LongArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("arguments-too-long-to-confirm", Text(result), StringComparison.Ordinal);
		Assert.Equal(0, questions);
		Assert.Equal(0, tool.Runs);
	}

	[Fact]
	public async Task CallWithTooLongArgumentsIsRefusedForAClientThatShowsPanelsAndNothingRuns()
	{
		CountingCloseTool tool = new();

		await using ToolServer server = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true, replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync("inventor_close_documents", LongArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError);
		Assert.Contains("arguments-too-long-to-confirm", Text(result), StringComparison.Ordinal);
		Assert.Null(result.Meta?["inventormcp/confirmation"]);
		Assert.False(Directory.Exists(server.ConfirmationFolder));
		Assert.Equal(0, tool.Runs);
	}

	[Fact]
	public async Task CallWithArgumentsAtTheLimitIsAsked()
	{
		CountingCloseTool tool = new();
		int questions = 0;
		string under = new('a', ToolPipeline.ConfirmableArgumentsLimit - ToolPipeline.ArgumentsLine(new Dictionary<string, JsonElement> { ["under"] = JsonSerializer.SerializeToElement(""), ["allowUnsavedChanges"] = JsonSerializer.SerializeToElement(false) }).Length);

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(request, _) =>
			{
				questions++;

				// Nothing is cut: the question holds all of the text.
				Assert.Contains(under, request!.Message, StringComparison.Ordinal);

				return ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("allow") });
			},
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = under, ["allowUnsavedChanges"] = false },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, result.IsError);
		Assert.Equal(1, questions);
		Assert.Equal(1, tool.Runs);
	}

	[Fact]
	public async Task PanelShowsAllOfTheArgumentsAndNotJustTheFirst4000Characters()
	{
		await using ToolServer server = await ToolServer.StartAsync(new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true), panels: true);
		string under = new string('a', 10_000) + "END";

		CallToolResult waiting = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = under },
			cancellationToken: TestContext.Current.CancellationToken);

		string shown = Assert.IsType<JsonObject>(waiting.Meta?["inventormcp/confirmation"])["arguments"]!.GetValue<string>();
		Assert.Contains(under, shown, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("maybe")]
	[InlineData("ALLOW")]
	[InlineData("deny")]
	[InlineData("")]
	public async Task UnknownAnswerInTheQuestionDeniesTheCall(string answer)
	{
		CountingCloseTool tool = new();

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(_, _) => ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer(answer) }),
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("denied-by-user", Text(result), StringComparison.Ordinal);
		Assert.Equal(0, tool.Runs);
	}

	[Fact]
	public async Task AnswerThatIsNotAStringDeniesTheCall()
	{
		CountingCloseTool tool = new();

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(_, _) => ValueTask.FromResult(new ElicitResult
			{
				Action = "accept",
				Content = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["answer"] = JsonSerializer.SerializeToElement(true) }
			}),
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("denied-by-user", Text(result), StringComparison.Ordinal);
		Assert.Equal(0, tool.Runs);
	}

	[Fact]
	public async Task AlwaysAllowAnswerThatTheQuestionDidNotOfferDeniesTheCall()
	{
		CountingCloseTool tool = new();

		// No CanAlwaysAllow, so the question has no "don't ask again" answer.
		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: true),
			(_, _) => ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("always-allow") }),
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("denied-by-user", Text(result), StringComparison.Ordinal);
		Assert.Equal(0, tool.Runs);
	}

	[Fact]
	public async Task AcceptWithNoFieldStillAllowsTheCall()
	{
		CountingCloseTool tool = new();

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(_, _) => ValueTask.FromResult(new ElicitResult { Action = "accept" }),
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(result.IsError is not true, Text(result));
		Assert.Equal(1, tool.Runs);
	}

	[Fact]
	public async Task QuestionForACloseThatThrowsAwayUnsavedChangesSaysTheChangesAreLost()
	{
		List<string> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(request, _) =>
			{
				questions.Add(request!.Message);

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			});

		_ = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work", ["allowUnsavedChanges"] = true },
			cancellationToken: TestContext.Current.CancellationToken);
		_ = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(2, questions.Count);
		Assert.Contains("unsaved changes of each document that it closes are lost", questions[0], StringComparison.Ordinal);
		Assert.DoesNotContain("are lost", questions[1], StringComparison.Ordinal);
	}

	[Fact]
	public async Task PanelMetaSaysWhenTheCallThrowsAwayUnsavedChanges()
	{
		await using ToolServer server = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true);

		CallToolResult discards = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work", ["allowUnsavedChanges"] = true },
			cancellationToken: TestContext.Current.CancellationToken);
		CallToolResult keeps = await server.Client.CallToolAsync(
			"inventor_close_documents",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["under"] = "C:\\Work" },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(discards.Meta?["inventormcp/confirmation"]?["discardsUnsavedChanges"]?.GetValue<bool>());
		Assert.False(keeps.Meta?["inventormcp/confirmation"]?["discardsUnsavedChanges"]?.GetValue<bool>());
		// A call that throws away unsaved changes never offers "Always allow".
		Assert.False(discards.Meta?["inventormcp/confirmation"]?["canAlwaysAllow"]?.GetValue<bool>());
	}

	[Theory]
	[InlineData("\u202E", "\\u202E")]
	[InlineData("\u200B", "\\u200B")]
	[InlineData("\u2066", "\\u2066")]
	[InlineData("\u2028", "\\u2028")]
	[InlineData("\u2029", "\\u2029")]
	[InlineData("\u0001", "\\u0001")]
	[InlineData("\u007F", "\\u007F")]
	[InlineData("\uFEFF", "\\uFEFF")]
	public void VisibleEscapesACharacterThatAPersonCannotSee(string character, string escaped)
	{
		string json = $"{{\"under\":\"a{character}b\"}}";

		string result = ToolPipeline.Visible(json);

		Assert.Equal($"{{\"under\":\"a{escaped}b\"}}", result);
		Assert.DoesNotContain(character, result, StringComparison.Ordinal);

		// The escape is the same value in JSON.
		Assert.Equal($"a{character}b", JsonNode.Parse(result)!["under"]!.GetValue<string>());
	}

	[Fact]
	public void VisibleKeepsTextThatAPersonCanSee()
	{
		const string Json = "{\"under\":\"C:\\\\Work\\t\\r\\n é 日本 \\ud83d\\ude00\"}";
		const string WithCharacters = "{\n\t\"under\": \"é 日本 😀\"\r\n}";

		Assert.Equal(Json, ToolPipeline.Visible(Json));
		Assert.Equal(WithCharacters, ToolPipeline.Visible(WithCharacters));
	}

	[Fact]
	public void ArgumentsLineNeverCutsAndEscapesInvisibleCharacters()
	{
		string under = new string('a', 10_000) + "\u202Eb";

		string line = ToolPipeline.ArgumentsLine(new Dictionary<string, JsonElement> { ["under"] = JsonSerializer.SerializeToElement(under) });

		Assert.EndsWith("\\u202Eb\"}", line, StringComparison.Ordinal);
		Assert.True(line.Length > 10_000);
		Assert.DoesNotContain('\u202E', line);
		Assert.Equal(under, JsonNode.Parse(line)!["under"]!.GetValue<string>());
	}

	/// <summary>
	/// 	The release that the start tests see as installed. Its program does not exist, so no test starts a real Inventor.
	/// </summary>
	private static readonly InventorRelease _fakeRelease = new(2025, 29, @"C:\InventorMcp.Tests\Missing\Inventor.exe", AddInDeployed: true);

	private static InventorInstallations FakeInstallations(IReadOnlyList<InventorRelease>? installed = null, IReadOnlyList<RunningInventor>? running = null, int? defaultYear = null) =>
		new(NullLogger<InventorInstallations>.Instance, () => installed ?? [_fakeRelease], _ => running ?? [], () => defaultYear);

	private static Dictionary<string, object?> StartArguments(bool? hidden = null, bool newInstance = false)
	{
		Dictionary<string, object?> arguments = new(StringComparer.Ordinal) { ["version"] = 2025 };

		if (hidden is { } value)
			arguments["hidden"] = value;

		if (newInstance)
			arguments["newInstance"] = true;

		return arguments;
	}

	/// <summary>
	/// 	The error of a start that tried to run the program, which proves that it did not stop at the question.
	/// </summary>
	private static void AssertWentOnToStart(CallToolResult result) =>
		Assert.Contains("start-failed", Text(result), StringComparison.Ordinal);

	/// <summary>
	/// 	A hidden Inventor of this server that still loads. The test process stands for it.
	/// </summary>
	private static (InventorInstallations Installations, StartedInventors Started) LoadingHidden()
	{
		StartedInventors started = new(static _ => DateTime.UnixEpoch);
		started.Add(Environment.ProcessId);

		return (FakeInstallations(running: [new RunningInventor(Environment.ProcessId, null, null, HasMainWindow: false, 2025, IsAutomation: true)]), started);
	}

	private static ValueTask<ElicitResult> NoQuestionAsync(ElicitRequestParams? request, CancellationToken cancellationToken) =>
		throw new InvalidOperationException("The start asked a question.");

	[Theory]
	[InlineData(null)]
	[InlineData(true)]
	public async Task StartUsesItsOwnHiddenInventorThatStillLoads(bool? hidden)
	{
		(InventorInstallations installations, StartedInventors started) = LoadingHidden();
		await using ToolServer server = await ToolServer.StartAsync(_allTools, NoQuestionAsync, installations: installations, started: started);

		CallToolResult result = await server.Client.CallToolAsync("inventor_start", StartArguments(hidden), cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("still-starting", Text(result), StringComparison.Ordinal);
		Assert.Contains(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), Text(result), StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(true, true)]
	[InlineData(false, false)]
	public async Task StartOpensOneMoreInventorWhenTheCallSaysSo(bool hidden, bool newInstance)
	{
		(InventorInstallations installations, StartedInventors started) = LoadingHidden();
		await using ToolServer server = await ToolServer.StartAsync(_allTools, NoQuestionAsync, installations: installations, started: started);

		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(hidden, newInstance), cancellationToken: TestContext.Current.CancellationToken));
	}

	/// <summary>
	/// 	The session uses its own hidden Inventor again, with no question and no second process.
	/// </summary>
	[Fact]
	public async Task StartUsesItsOwnHiddenInventorThatHostsTheBridge()
	{
		await using TestPipeServer inventor = new();
		inventor.Listen();
		(InventorInstallations installations, StartedInventors started) = LoadingHidden();
		ReleaseSelection selection = new(inventor.Prefix, environmentValue: string.Empty, isAutomation: static _ => true, isAddInDeployed: static _ => true);
		// The test process hosts the pipe, and it is not Inventor, so the check of the host accepts it.
		await using BridgeClient bridge = new(
			NullLogger<BridgeClient>.Instance, new FakeDialogs(), TimeProvider.System, selection, static () => DialogSettings.Defaults, static _ => null, static _ => [], static _ => true, static _ => true);
		await using ToolServer server = await ToolServer.StartAsync(_allTools, NoQuestionAsync, installations: installations, started: started, selection: selection, bridge: bridge);

		Task<CallToolResult> call = server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken).AsTask();
		TestConnection connection = await inventor.AcceptAsync();
		TestRequest request = await connection.ReadRequestAsync();
		Assert.Equal(BridgeOperations.Session, request.Operation);
		await connection.RespondAsync(request.Id, new SessionInfo("2025", 2025, Environment.ProcessId, null, 0, IsBusy: false));

		Assert.Contains("already-running", Text(await call), StringComparison.Ordinal);
		Assert.Equal(Environment.ProcessId, selection.ChosenProcessId);
	}

	[Fact]
	public async Task StartDoesNotAskAboutAReleaseThatCannotStart()
	{
		InventorInstallations notDeployed = FakeInstallations([_fakeRelease with { AddInDeployed = false }]);
		await using (ToolServer server = await ToolServer.StartAsync(_allTools, NoQuestionAsync, installations: notDeployed))
		{
			CallToolResult result = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);
			Assert.Contains("addin-not-deployed", Text(result), StringComparison.Ordinal);
		}

		InventorInstallations noBridge = FakeInstallations(running: [new RunningInventor(4242, null, null, HasMainWindow: true, 2025)]);
		await using (ToolServer server = await ToolServer.StartAsync(_allTools, NoQuestionAsync, installations: noBridge))
		{
			CallToolResult result = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);
			Assert.Contains("inventor-starting-or-no-bridge", Text(result), StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task StartPanelAsksAndSavesTheChoiceOneTime()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, panels: true);

		McpClientTool start = (await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single(static tool => tool.Name == "inventor_start");
		Assert.Equal("ui://inventor-mcp/panel.html", PanelUri(start));

		CallToolResult waiting = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, waiting.IsError);
		Assert.Contains("waiting-for-user", Text(waiting), StringComparison.Ordinal);
		JsonNode question = waiting.Meta![ConfirmationPanel.StartChoiceKey]!;
		Assert.True(question["canRemember"]!.GetValue<bool>());
		Assert.Contains("inventor_start waiting-for-user", server.Outcomes);

		Dictionary<string, object?> answer = new(StringComparer.Ordinal)
		{
			["token"] = question["token"]!.GetValue<string>(),
			["digest"] = question["digest"]!.GetValue<string>(),
			["answer"] = "hidden",
			["remember"] = true
		};

		// Reading the state does not use the token up.
		await AssertQuestionStateAsync(server, question["token"]!.GetValue<string>(), waiting: true, answer: null, saved: false);

		CallToolResult chosen = await server.Client.CallToolAsync(ConfirmationPanel.ChooseStartTool, answer, cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, chosen.IsError);
		Assert.True(chosen.Meta![ConfirmationPanel.StartSavedKey]!.GetValue<bool>());
		Assert.Contains("\"startMode\": \"hidden\"", await File.ReadAllTextAsync(server.SettingsFile, TestContext.Current.CancellationToken), StringComparison.Ordinal);

		CallToolResult again = await server.Client.CallToolAsync(ConfirmationPanel.ChooseStartTool, answer, cancellationToken: TestContext.Current.CancellationToken);
		Assert.True(again.IsError);
		Assert.Contains("token-not-valid", Text(again), StringComparison.Ordinal);

		await AssertQuestionStateAsync(server, question["token"]!.GetValue<string>(), waiting: false, "hidden", saved: true);

		// The saved choice applies to the next start, which asks nothing.
		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task ConfirmDoesNotRunAStartQuestion()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, panels: true);

		CallToolResult waiting = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);
		JsonNode question = waiting.Meta![ConfirmationPanel.StartChoiceKey]!;

		CallToolResult confirmed = await server.Client.CallToolAsync(
			ConfirmationPanel.ConfirmTool,
			new Dictionary<string, object?>(StringComparer.Ordinal)
			{
				["token"] = question["token"]!.GetValue<string>(),
				["digest"] = question["digest"]!.GetValue<string>(),
				["answer"] = "allow"
			},
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.True(confirmed.IsError);
		Assert.Contains("token-not-valid", Text(confirmed), StringComparison.Ordinal);
	}

	[Fact]
	public async Task StartPanelCancelStartsNothingAndSavesNothing()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, panels: true);

		CallToolResult waiting = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);
		JsonNode question = waiting.Meta![ConfirmationPanel.StartChoiceKey]!;

		CallToolResult canceled = await server.Client.CallToolAsync(
			ConfirmationPanel.ChooseStartTool,
			new Dictionary<string, object?>(StringComparer.Ordinal)
			{
				["token"] = question["token"]!.GetValue<string>(),
				["digest"] = question["digest"]!.GetValue<string>(),
				["answer"] = "cancel",
				["remember"] = true
			},
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, canceled.IsError);
		Assert.Contains("canceled", Text(canceled), StringComparison.Ordinal);
		Assert.False(File.Exists(server.SettingsFile));
		await AssertQuestionStateAsync(server, question["token"]!.GetValue<string>(), waiting: false, "cancel", saved: false);
	}

	[Theory]
	[InlineData("decline", "canceled")]
	[InlineData("cancel", "start-mode-required")]
	public async Task StartQuestionWithoutAChoiceStartsNothing(string action, string status)
	{
		List<ElicitRequestParams?> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			_allTools,
			(request, _) =>
			{
				questions.Add(request);
				return ValueTask.FromResult(new ElicitResult { Action = action });
			});

		CallToolResult result = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);

		ElicitRequestParams question = Assert.Single(questions)!;
		Assert.Contains("window", question.RequestedSchema!.Properties.Keys);

		Assert.Contains(status, Text(result), StringComparison.Ordinal);
		Assert.Contains("Nothing was started", Text(result), StringComparison.Ordinal);
	}

	private static ValueTask<ElicitResult> CancelAsync(ElicitRequestParams? request, CancellationToken cancellationToken) =>
		ValueTask.FromResult(new ElicitResult { Action = "cancel" });

	/// <summary>
	/// 	A client session of <c>claude -p</c>, with a time limit that a slow test machine cannot reach.
	/// </summary>
	private static ClientSession PrintMode => new("sdk-cli", TimeSpan.FromMinutes(5));

	[Fact]
	public async Task StartWithNoPersonGoesOnAfterTheClosedQuestion()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, CancelAsync, session: PrintMode);

		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task DeclineStartsNothingAlsoWithNoPerson()
	{
		await using ToolServer server = await ToolServer.StartAsync(
			_allTools,
			static (_, _) => ValueTask.FromResult(new ElicitResult { Action = "decline" }),
			session: PrintMode);

		CallToolResult result = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("canceled", Text(result), StringComparison.Ordinal);
	}

	[Fact]
	public async Task SlowCancelStartsNothingWhenTheVariableIsInherited()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools, CancelAsync, session: new ClientSession("sdk-cli", TimeSpan.Zero));

		CallToolResult result = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("start-mode-required", Text(result), StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(2026, "2026")]
	[InlineData(null, "2027")]
	[InlineData(2025, "2027")]
	[InlineData(2024, "2027")]
	public async Task StartWithNoPersonUsesTheDefaultReleaseThenTheNewest(int? defaultYear, string expected)
	{
		// The add-in is not deployed for 2025, so 2025 cannot start also as the default.
		InventorInstallations installations = FakeInstallations(
			[_fakeRelease with { AddInDeployed = false }, _fakeRelease with { Year = 2026 }, _fakeRelease with { Year = 2027 }],
			defaultYear: defaultYear);

		await using ToolServer server = await ToolServer.StartAsync(_allTools, CancelAsync, installations: installations, session: PrintMode);

		CallToolResult result = await server.Client.CallToolAsync("inventor_start", cancellationToken: TestContext.Current.CancellationToken);

		AssertWentOnToStart(result);
		Assert.Contains($"Autodesk Inventor {expected}", Text(result), StringComparison.Ordinal);
	}

	[Fact]
	public async Task StartWithAPersonDoesNotChooseTheRelease()
	{
		InventorInstallations installations = FakeInstallations([_fakeRelease with { Year = 2026 }, _fakeRelease with { Year = 2027 }], defaultYear: 2026);
		await using ToolServer server = await ToolServer.StartAsync(_allTools, installations: installations);

		CallToolResult result = await server.Client.CallToolAsync("inventor_start", cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("version-required", Text(result), StringComparison.Ordinal);
	}

	[Fact]
	public async Task StartUsesTheReleaseThatTheUserChose()
	{
		int questions = 0;

		// The window question comes after the release question, in the same call.
		await using ToolServer server = await ToolServer.StartAsync(
			_allTools,
			(request, _) =>
			{
				questions++;

				return ValueTask.FromResult(request?.RequestedSchema?.Properties.ContainsKey("release") is true
					? new ElicitResult { Action = "accept", Content = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["release"] = JsonSerializer.SerializeToElement("2026") } }
					: new ElicitResult { Action = "decline" });
			},
			installations: TwoReleases());

		CallToolResult asked = await server.Client.CallToolAsync("inventor_start", cancellationToken: TestContext.Current.CancellationToken);

		Assert.Contains("canceled", Text(asked), StringComparison.Ordinal);
		Assert.Equal(2, questions);

		CallToolResult result = await server.Client.CallToolAsync(
			"inventor_start",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["hidden"] = true },
			cancellationToken: TestContext.Current.CancellationToken);

		AssertWentOnToStart(result);
		Assert.Contains("Autodesk Inventor 2026", Text(result), StringComparison.Ordinal);
		Assert.Equal(3, questions);
	}

	[Fact]
	public async Task StartAsksAlsoWhenTheClientSendsAStateAndAnAnswer()
	{
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			_allTools,
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "decline" });
			},
			installations: TwoReleases());

		// The answer to a question that the server did not ask.
		CallToolResult result = await server.Client.CallToolAsync(
			new CallToolRequestParams
			{
				Name = "inventor_start",
				RequestState = "choose-release",
				InputResponses = new Dictionary<string, InputResponse>(StringComparer.Ordinal)
				{
					["release"] = InputResponse.FromElicitResult(new ElicitResult
					{
						Action = "accept",
						Content = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["release"] = JsonSerializer.SerializeToElement("2026") }
					})
				}
			},
			TestContext.Current.CancellationToken);

		Assert.Contains("canceled", Text(result), StringComparison.Ordinal);
		Assert.Equal(1, questions);
	}

	private static InventorInstallations TwoReleases() =>
		FakeInstallations([_fakeRelease with { Year = 2026 }, _fakeRelease with { Year = 2027 }]);

	[Fact]
	public async Task StartWithNoPersonDoesNotStopForAnInventorWithNoBridge()
	{
		InventorInstallations installations = FakeInstallations(running: [new RunningInventor(Environment.ProcessId, null, null, HasMainWindow: true, 2025)]);
		await using ToolServer server = await ToolServer.StartAsync(_allTools, CancelAsync, installations: installations, session: PrintMode);

		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task StartQuestionAnswerIsSavedWhenTheUserAsks()
	{
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			_allTools,
			(_, _) =>
			{
				questions++;
				return ValueTask.FromResult(new ElicitResult
				{
					Action = "accept",
					Content = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
					{
						["window"] = JsonSerializer.SerializeToElement("visible"),
						["remember"] = JsonSerializer.SerializeToElement(true)
					}
				});
			});

		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken));
		Assert.Contains("\"startMode\": \"visible\"", await File.ReadAllTextAsync(server.SettingsFile, TestContext.Current.CancellationToken), StringComparison.Ordinal);

		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken));
		Assert.Equal(1, questions);
	}

	[Theory]
	[InlineData(null, true)]
	[InlineData(StartMode.Ask, false)]
	public async Task StartQuestionOffersToRememberOnlyWhenTheChoiceWouldApply(string? variable, bool offered)
	{
		ElicitRequestParams? question = null;

		await using ToolServer server = await ToolServer.StartAsync(
			_allTools with { VariableStartMode = variable },
			(request, _) =>
			{
				question = request;

				// A client can send a field that the form does not have.
				return ValueTask.FromResult(new ElicitResult
				{
					Action = "accept",
					Content = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
					{
						["window"] = JsonSerializer.SerializeToElement("visible"),
						["remember"] = JsonSerializer.SerializeToElement(true)
					}
				});
			});

		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken));

		Assert.Equal(offered, question!.RequestedSchema!.Properties.ContainsKey("remember"));
		Assert.Equal(offered, File.Exists(server.SettingsFile) && (await File.ReadAllTextAsync(server.SettingsFile, TestContext.Current.CancellationToken)).Contains("\"startMode\": \"visible\"", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData(null, true)]
	[InlineData(StartMode.Visible, null)]
	[InlineData(StartMode.Hidden, null)]
	public async Task StartAsksNothingWhenTheCallOrTheVariableDecides(string? variable, bool? hidden)
	{
		SafetySettings settings = variable is null ? _allTools : _allTools with { VariableStartMode = variable };

		await using ToolServer server = await ToolServer.StartAsync(
			settings,
			NoQuestionAsync);

		AssertWentOnToStart(await server.Client.CallToolAsync("inventor_start", StartArguments(hidden), cancellationToken: TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task StartWithNoWayToAskTellsTheModelToAsk()
	{
		await using ToolServer server = await ToolServer.StartAsync(_allTools);

		CallToolResult result = await server.Client.CallToolAsync("inventor_start", StartArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, result.IsError);
		Assert.Contains("start-mode-required", Text(result), StringComparison.Ordinal);
	}

	/// <summary>
	/// 	Settings in which only the files decide the confirmation, so the "Always allow" list applies.
	/// </summary>
	private static SafetySettings AlwaysAllowSettings { get; } = new(ReadOnlyTools: false, ConfirmWriteTools: true) { CanAlwaysAllow = true };

	private static Dictionary<string, JsonElement> Answer(string answer) =>
		new(StringComparer.Ordinal) { ["answer"] = JsonSerializer.SerializeToElement(answer) };

	/// <summary>
	/// 	Acts as <c>inventor_set_parameters</c> on a document with unsaved changes that a person made: the add-in refuses
	/// 	until the call has <c>allowUnsavedChanges</c>.
	/// </summary>
	private sealed class UnsavedDocumentTool
	{
		public int Runs { get; private set; }

		public McpServerTool Tool { get; }

		public UnsavedDocumentTool() =>
			Tool = McpServerTool.Create(
				(bool allowUnsavedChanges) =>
				{
					if (allowUnsavedChanges is false)
						return """{"error":"unsaved-changes","message":"'Part1' has unsaved changes that no tool call made, ex. the user's own edits in Inventor."}""";

					Runs++;

					return """{"document":"Part1","succeeded":1}""";
				},
				new McpServerToolCreateOptions { Name = "inventor_set_parameters", Title = "Set several parameters", Destructive = true });
	}

	private static Dictionary<string, object?> UnsavedArguments(bool modelFlag = false) =>
		new(StringComparer.Ordinal) { ["allowUnsavedChanges"] = modelFlag };

	[Fact]
	public async Task UnsavedChangesOfThePersonAskAboutTheDocument()
	{
		UnsavedDocumentTool tool = new();
		List<ElicitRequestParams> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings with { DefaultAlwaysAllowTools = ["inventor_set_parameters"], AlwaysAllowTools = ["inventor_set_parameters"] },
			(request, _) =>
			{
				questions.Add(request!);

				return ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("allow") });
			},
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.NotEqual(true, result.IsError);
		Assert.Equal(1, tool.Runs);

		ElicitRequestParams question = Assert.Single(questions);
		Assert.StartsWith("Part1 has unsaved changes that you made in Inventor", question.Message, StringComparison.Ordinal);

		ElicitRequestParams.TitledSingleSelectEnumSchema answers = Assert.IsType<ElicitRequestParams.TitledSingleSelectEnumSchema>(question.RequestedSchema?.Properties["answer"]);
		Assert.Equal(["Yes", "Yes, and don't ask again for documents with my unsaved changes", "No"], answers.OneOf.Select(static option => option.Title));
	}

	[Fact]
	public async Task FlagOfTheModelDoesNotSkipTheQuestion()
	{
		UnsavedDocumentTool tool = new();
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings with { DefaultAlwaysAllowTools = ["inventor_set_parameters"], AlwaysAllowTools = ["inventor_set_parameters"] },
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("deny") });
			},
			replace: tool.Tool);

		CallToolResult result = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(modelFlag: true), cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, questions);
		Assert.Equal(0, tool.Runs);
		Assert.Contains("denied-by-user", Text(result), StringComparison.Ordinal);
		Assert.Contains("Ask the user to save Part1", Text(result), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DontAskAgainForUnsavedChangesAppliesToEachTool()
	{
		UnsavedDocumentTool tool = new();
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings with { DefaultAlwaysAllowTools = ["inventor_set_parameters"], AlwaysAllowTools = ["inventor_set_parameters"] },
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "accept", Content = Answer("always-allow") });
			},
			replace: tool.Tool);

		_ = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(), cancellationToken: TestContext.Current.CancellationToken);
		_ = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, questions);
		Assert.Equal(2, tool.Runs);

		string file = await File.ReadAllTextAsync(server.SettingsFile, TestContext.Current.CancellationToken);
		Assert.Contains("\"alwaysAllowUnsavedChanges\": true", file, StringComparison.Ordinal);
		Assert.DoesNotContain("alwaysAllowTools\": [", file, StringComparison.Ordinal);
	}

	[Fact]
	public async Task WriteQuestionAndUnsavedQuestionAreTwoQuestions()
	{
		UnsavedDocumentTool tool = new();
		List<string> questions = [];

		await using ToolServer server = await ToolServer.StartAsync(
			AlwaysAllowSettings,
			(request, _) =>
			{
				questions.Add(request!.Message);

				return ValueTask.FromResult(new ElicitResult { Action = "accept" });
			},
			replace: tool.Tool);

		_ = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(), cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(2, questions.Count);
		Assert.StartsWith("The model wants to call inventor_set_parameters", questions[0], StringComparison.Ordinal);
		Assert.StartsWith("Part1 has unsaved changes", questions[1], StringComparison.Ordinal);
		Assert.Equal(1, tool.Runs);
	}

	[Fact]
	public async Task PanelAsksAboutUnsavedChangesAfterAllow()
	{
		UnsavedDocumentTool tool = new();

		await using ToolServer server = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true, replace: tool.Tool);

		CallToolResult waiting = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(), cancellationToken: TestContext.Current.CancellationToken);
		JsonNode write = Assert.IsType<JsonObject>(waiting.Meta?["inventormcp/confirmation"]);
		Assert.Equal("write", write["kind"]!.GetValue<string>());

		// Allow in the panel runs the call, which finds the unsaved changes and asks again in the same panel.
		CallToolResult allowed = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = write["token"]!.GetValue<string>(), ["answer"] = "allow", ["digest"] = write["digest"]!.GetValue<string>() },
			cancellationToken: TestContext.Current.CancellationToken);

		JsonNode unsaved = Assert.IsType<JsonObject>(allowed.Meta?["inventormcp/confirmation"]);
		Assert.Equal("unsaved-changes", unsaved["kind"]!.GetValue<string>());
		Assert.Equal("Part1", unsaved["document"]!.GetValue<string>());
		Assert.Equal(0, tool.Runs);
		await AssertQuestionStateAsync(server, write["token"]!.GetValue<string>(), waiting: false, "second-question", saved: false);

		CallToolResult always = await server.Client.CallToolAsync(
			"inventor_confirm",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["token"] = unsaved["token"]!.GetValue<string>(), ["answer"] = "always-allow", ["digest"] = unsaved["digest"]!.GetValue<string>() },
			cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(1, tool.Runs);
		Assert.True(always.Meta?["inventormcp/always-allow"]?["saved"]?.GetValue<bool>());
		Assert.Equal("unsaved-changes", always.Meta?["inventormcp/always-allow"]?["kind"]?.GetValue<string>());
		await AssertQuestionStateAsync(server, unsaved["token"]!.GetValue<string>(), waiting: false, "always-allow", saved: true);
	}

	/// <summary>
	/// 	The second question comes from the panel process. The process that owns the Inventor knows only the first token.
	/// </summary>
	[Fact]
	public async Task HangAfterTheUnsavedQuestionOffersEndInventor()
	{
		await using TestBridge bridge = new(readProcessorTime: static _ => TimeSpan.Zero);
		(Task<string> hung, _, _) = await bridge.StartCallAsync();
		await NotRespondingTests.AdvanceAsync(bridge, hung, NotRespondingTests.PastTheLimit);
		_ = await Assert.ThrowsAsync<InventorBridgeException>(() => hung);

		McpServerTool tool = McpServerTool.Create(
			static (bool allowUnsavedChanges) => allowUnsavedChanges
				? """{"error":"inventor-not-responding","message":"No answer."}"""
				: """{"error":"unsaved-changes","message":"'Part1' has unsaved changes that no tool call made."}""",
			new McpServerToolCreateOptions { Name = "inventor_set_parameters", Title = "Set several parameters", Destructive = true });

		await using ToolServer panel = await ToolServer.StartAsync(AlwaysAllowSettings, panels: true, replace: tool, selection: bridge.Selection, bridge: bridge.Client);
		PendingConfirmations owner = new(panel.ConfirmationFolder, TimeProvider.System);
		PendingToken first = owner.Add(
			"inventor_set_parameters",
			new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["allowUnsavedChanges"] = JsonSerializer.SerializeToElement(false) },
			releaseYear: 2025,
			Environment.ProcessId,
			canEnd: true);

		JsonNode write = new JsonObject { ["token"] = first.Token, ["digest"] = first.Digest };
		JsonNode unsaved = (await AnswerAsync(panel, write, "allow")).Meta![ConfirmationPanel.ConfirmationKey]!;
		Assert.Equal("unsaved-changes", unsaved["kind"]!.GetValue<string>());

		JsonNode end = (await AnswerAsync(panel, unsaved, "allow")).Meta![ConfirmationPanel.ConfirmationKey]!;
		Assert.True(end["endsByForce"]!.GetValue<bool>());
		Assert.True(owner.DidNotRespond(Environment.ProcessId));

		Task<CallToolResult> ended = AnswerAsync(panel, end, "allow");
		(string Token, int ProcessId)? request = null;
		await TestBridge.WaitUntilAsync(() =>
		{
			request = owner.TakeEndRequest();
			return request is not null;
		});
		Assert.Equal((first.Token, Environment.ProcessId), request);
		owner.RecordEndResult(first.Token, """{"status":"ended"}""");
		Assert.Contains("ended", Text(await ended), StringComparison.Ordinal);
	}

	[Fact]
	public async Task NoQuestionAboutUnsavedChangesWhenTheConfirmationIsOff()
	{
		UnsavedDocumentTool tool = new();
		int questions = 0;

		await using ToolServer server = await ToolServer.StartAsync(
			new SafetySettings(ReadOnlyTools: false, ConfirmWriteTools: false),
			(_, _) =>
			{
				questions++;

				return ValueTask.FromResult(new ElicitResult { Action = "accept" });
			},
			replace: tool.Tool);

		CallToolResult refused = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(), cancellationToken: TestContext.Current.CancellationToken);
		CallToolResult flagged = await server.Client.CallToolAsync("inventor_set_parameters", UnsavedArguments(modelFlag: true), cancellationToken: TestContext.Current.CancellationToken);

		Assert.Equal(0, questions);
		Assert.Contains("unsaved-changes", Text(refused), StringComparison.Ordinal);
		Assert.DoesNotContain("error", Text(flagged), StringComparison.Ordinal);
	}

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

	/// <summary>
	/// 	A failed call does not give the message, because the model then has another problem to tell.
	/// </summary>
	[Fact]
	public async Task FirstGoodResultHasTheUpdateMessageOneTime()
	{
		string stateFile = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", $"{Guid.NewGuid():N}.UpdateCheck.json");
		_ = Directory.CreateDirectory(Path.GetDirectoryName(stateFile)!);
		// Checked just now, so the server sends no request.
		await File.WriteAllTextAsync(
			stateFile,
			JsonSerializer.Serialize(new { checkedAt = DateTimeOffset.UtcNow, latestStable = "5.3.0" }),
			TestContext.Current.CancellationToken);

		UpdateCheck updates = new("5.2.0", static () => "5.2.0", stateFile, TimeProvider.System, new HttpClientHandler(), NullLogger.Instance);
		await using ToolServer server = await ToolServer.StartAsync(_allTools, updates: updates);

		CallToolResult failed = await SkillAsync("read", "no-such-skill");
		CallToolResult first = await SkillAsync("list", name: null);
		CallToolResult second = await SkillAsync("list", name: null);

		Assert.True(failed.IsError);
		Assert.DoesNotContain(failed.Content, IsUpdateMessage);
		Assert.DoesNotContain(second.Content, IsUpdateMessage);

		// Last, so the result of the tool stays the first text.
		string text = Assert.IsType<TextContentBlock>(first.Content[^1]).Text;
		Assert.Contains("\"available\":\"5.3.0\"", text, StringComparison.Ordinal);
		Assert.Contains("dotnet tool exec TylerWarner.Inventor.Mcp@5.3.0 install", text, StringComparison.Ordinal);
		Assert.Contains("Do not run it yourself", text, StringComparison.Ordinal);

		File.Delete(stateFile);

		static bool IsUpdateMessage(ContentBlock block) => block is TextContentBlock { Text: { } value } && value.Contains("serverUpdate", StringComparison.Ordinal);

		async Task<CallToolResult> SkillAsync(string action, string? name) => await server.Client.CallToolAsync(
			"inventor_skill",
			new Dictionary<string, object?>(StringComparer.Ordinal) { ["action"] = action, ["name"] = name },
			cancellationToken: TestContext.Current.CancellationToken);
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
	/// 	The URI of the panel of a tool, or null when the tool has no panel.
	/// </summary>
	private static string? PanelUri(McpClientTool tool) => tool.ProtocolTool.Meta?["ui"]?["resourceUri"]?.GetValue<string>();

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
	private sealed class ToolServer(IHost host, McpClient client, string confirmationFolder, ConcurrentQueue<string> outcomes, string settingsFile, TestInventor? inventor) : IAsyncDisposable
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
			bool panels = false,
			McpServerTool? replace = null,
			string? confirmationFolder = null,
			string? settingsFile = null,
			InventorInstallations? installations = null,
			StartedInventors? started = null,
			ReleaseSelection? selection = null,
			BridgeClient? bridge = null,
			ClientSession? session = null,
			bool inventorRuns = true,
			UpdateCheck? updates = null)
		{
			// The server asks about a write call only when it can reach Inventor.
			TestInventor? inventor = null;

			if (inventorRuns && settings.ConfirmWriteTools && bridge is null && selection is null)
			{
				inventor = new TestInventor();
				bridge = inventor.Bridge.Client;
				selection = inventor.Bridge.Selection;
			}

			Pipe toServer = new();
			Pipe toClient = new();
			confirmationFolder ??= Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", Guid.NewGuid().ToString("N"));
			settingsFile ??= Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", $"{Guid.NewGuid():N}.ToolSettings.json");
			ConcurrentQueue<string> outcomes = new();
			PendingConfirmations confirmations = new(confirmationFolder, TimeProvider.System);

			HostApplicationBuilder builder = Host.CreateApplicationBuilder();
			_ = builder.Logging.ClearProviders();
			_ = builder.Services.AddInventorServices(new SkillCatalog(), static () => DialogSettings.Defaults);
			_ = builder.Services.AddSingleton(confirmations);
			_ = builder.Services.AddSingleton(installations ?? FakeInstallations());
			_ = builder.Services.AddSingleton(started ?? new StartedInventors());
			// Never the variable of the client that runs the tests.
			_ = builder.Services.AddSingleton(session ?? new ClientSession(entrypoint: null));
			// A prefix of this test only, so a start never finds a real Inventor on the test machine.
			_ = builder.Services.AddSingleton(selection ?? new ReleaseSelection($"InventorMcp.Test.{Guid.NewGuid():N}", environmentValue: string.Empty));
			_ = builder.Services.AddSingleton(new AlwaysAllowList(settingsFile, settings, confirmations));

			if (bridge is not null)
				_ = builder.Services.AddSingleton(bridge);

			if (updates is not null)
				_ = builder.Services.AddSingleton(updates);

			_ = builder.Services.AddMcpServer()
				.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream())
				.WithInventorTools(settings)
				.WithInventorPanels(settings)
				.WithInventorCallFilter(settings, (tool, outcome, _, _) => outcomes.Enqueue($"{tool} {outcome}"));

			// A tool of the server that a test replaces with its own, ex. one that acts as the add-in.
			if (replace is not null)
			{
				_ = builder.Services.PostConfigure<McpServerOptions>(options =>
				{
					if (options.ToolCollection is not { } tools)
						return;

					_ = tools.Remove(tools.First(tool => tool.ProtocolTool.Name == replace.ProtocolTool.Name));
					tools.Add(replace);
				});
			}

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

			return new ToolServer(host, client, confirmationFolder, outcomes, settingsFile, inventor);
		}

		public async ValueTask DisposeAsync()
		{
			await Client.DisposeAsync();
			await host.StopAsync(TestContext.Current.CancellationToken);
			host.Dispose();

			if (inventor is not null)
				await inventor.DisposeAsync();

			if (Directory.Exists(ConfirmationFolder))
				Directory.Delete(ConfirmationFolder, recursive: true);

			// File.Delete throws when the folder does not exist, which is so on a clean PC until another test makes it.
			if (File.Exists(SettingsFile))
				File.Delete(SettingsFile);
		}
	}

	/// <summary>
	/// 	An add-in that accepts the connection, and answers each request as if Inventor does not run.
	/// </summary>
	private sealed class TestInventor : IAsyncDisposable
	{
		private readonly CancellationTokenSource _ended = new();
		private readonly Task _answers;

		public TestBridge Bridge { get; } = new();

		public TestInventor()
		{
			Bridge.Server.Listen();
			_answers = Bridge.RefuseAllRequestsAsync(BridgeErrorCodes.NotRunning, _ended.Token);
		}

		public async ValueTask DisposeAsync()
		{
			await _ended.CancelAsync();
			await _answers;
			await Bridge.DisposeAsync();
			_ended.Dispose();
		}
	}
}
