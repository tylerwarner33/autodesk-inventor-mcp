using System.ComponentModel;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	The name of the snippet tool.
	/// </summary>
	internal const string EvalCSharpTool = "inventor_eval_csharp";

	[McpServerTool(Name = EvalCSharpTool, Title = "Run a C# snippet in Inventor", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
	[Description("""
		Runs a C# snippet inside the Inventor process against the live API. This is the general purpose tool: it reaches
		every member of the Inventor API, so use it for anything the other tools do not cover, such as creating sketches,
		features, or geometry.

		Before your first snippet, read the 'snippets' skill: inventor_skill with action 'read' and name 'snippets'. It
		gives the snippet host and its helpers. The Inventor API traps that make most snippets fail, ex. how to tell a
		text or boolean parameter from a numeric one, are in the 'inventor-api-traps' skill of the 'inventor-api'
		plugin. Read it too when your client has it.

		The snippet is Roslyn script code, not a full class. 'Application' and 'Document' are already in scope, and
		System, System.Collections.Generic, System.Linq and Inventor are imported. Call Log(...) to report progress,
		and end with an expression or a return statement to return a value. A list, dictionary, anonymous object, record
		or tuple of plain values comes back as JSON. Anything else, ex. an Inventor object, comes back as its ToString,
		which is often only its type name, so return the values you need.

		'Document' is null when no document is open and none is named. The snippet still runs, so it can open or
		create its own documents, ex. Application.Documents.Add, or run a plugin that does.

		Lengths are in centimeters and angles in radians, because those are Inventor's internal units. Convert with
		Document.UnitsOfMeasure.ConvertUnits or write expressions through parameters instead.

		Keep each call under 10 s. The snippet runs on Inventor's main thread, so Inventor processes no window messages
		until it returns. A long loop that creates or edits sketches, views or documents can fill the message queue and
		terminate Inventor. Split such a loop over several calls. A result from a call over 10 s carries a warning.
		wallClockMilliseconds minus elapsedMilliseconds is the time the call waited behind other work, or to open a
		document.

		A result over 40,000 characters keeps its start and its end, names a file with the full text, and has
		returnValueTruncated or outputTruncated. Return less, or filter, in place of a second run.

		This executes arbitrary code in the user's CAD session. Every snippet is written to an audit log. When the
		document has unsaved changes that no tool call made (ex. the user's own edits in Inventor), the server asks the
		user before the snippet runs, because that work cannot be recovered. Changes from earlier tool calls, and a
		document that a tool call opened, need no question. Prefer inventor_set_parameter for a change a parameter can
		express.

		Confirm with inventor_api_lookup that a member exists and what it takes before you use it in a snippet. A
		compile error for a member that does not exist carries a HINT with the near members of that type. Some members
		are typed as object and need a cast, ex. (double)parameter.Value. Some properties take arguments in the
		interop, so C# must call their accessor method: write parameter.get_Units(), not parameter.Units (CS1545).
		Calls from all clients run one at a time, so a
		slow call can be waiting behind other work.

		Helpers you can call:
		- OpenOrReuseDocument(fullFileName, visible = false) returns the open copy or opens it, and
		  CloseDocumentsOpenedHere() closes only the documents it opened, drawings first, with no save.
		- SaveDocument(document, allowReleaseChange = false, includeReferenced = false) saves a document that has a path. Use
		  it in place of Save and Save2. It throws, and saves nothing, when the save would change a file to a newer Inventor
		  release or update, when a file is read-only, or when a referenced document has unsaved changes. Pass
		  allowReleaseChange only after the user agrees.
		- ILogicAutomation(), ILogicRuleNames(document), ILogicRuleText(document, name),
		  SetILogicRuleText(document, name, text) and RunILogicRule(document, name) take any document type.
		- ToInches, FromInches, ToMillimeters, FromMillimeters (from and to centimeters), ToDegrees, FromDegrees.
		- TryGetUserParameter(document, name, out UserParameter parameter).
		- InTransaction(document, name, () => { ... }) runs the action as one Undo step on that document, and aborts the step if the action throws.
		- StartDeadline(seconds = 8) returns a guard for a loop: if (deadline.Passed) break;
		""")]
	public static Task<object> EvaluateCSharpAsync(
		BridgeClient bridge,
		ApiReferenceService apiReference,
		[Description("The C# snippet to run.")] string code,
		[Description("A display name, a full path, or a full document name (the path with the model state) of the open document. Omit for the active document: during an edit in place, that is the document in edit.")] string? documentName = null,
		[Description("Leave false. When the document has unsaved changes that no tool call made (ex. the user's own edits), the server asks the user and runs the call again if the user allows it. Set true only after the user agrees in the chat, for a client where the server cannot ask.")] bool allowUnsavedChanges = false,
		[Description("Turn iLogic rules off while the snippet runs, so a parameter change does not run them. They are turned back on after it, also after a failure. RulesEnabled is a setting of the whole session.")] bool suppressRules = false,
		CancellationToken cancellationToken = default) =>
		SafeAsync(() => WithRulesSuppressedAsync(
			bridge,
			suppressRules,
			async () => await AddFailureContextAsync(
				bridge,
				DiagnosticHints.Improve(
					await bridge.InvokeAsync<Contracts.Models.ExecutionResult>(
						BridgeOperations.EvalCSharp,
						new ExecuteRequest(ScriptPrelude.Apply(code), documentName, allowUnsavedChanges),
						cancellationToken).ConfigureAwait(false),
					apiReference,
					bridge.EffectiveReleaseYear),
				documentName,
				cancellationToken).ConfigureAwait(false),
			cancellationToken));

	/// <summary>
	/// 	Connects to Inventor before the user is asked to allow a call.
	/// </summary>
	/// <remarks>
	/// 	Without it, the user reads and allows a call that then fails with <c>inventor-not-running</c>.
	/// </remarks>
	/// <returns>
	/// 	The bridge error as the result that the tool gives for it, or null when the call can go on to the question.
	/// </returns>
	internal static async Task<CallToolResult?> ConnectionFailureAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
	{
		if (context.Services?.GetService<BridgeClient>() is not { } bridge)
			return null;

		bool connected = false;

		object failure = await SafeAsync(
			async () =>
			{
				await bridge.RequireConnectionAsync(cancellationToken).ConfigureAwait(false);

				return connected = true;
			},
			tool: context.Params.Name).ConfigureAwait(false);

		return connected
			? null
			: new CallToolResult
			{
				Content = [new TextContentBlock { Text = JsonSerializer.Serialize(failure, ToolPipeline.ResultSerializerOptions) }],
				IsError = true
			};
	}

	/// <summary>
	/// 	Compiles the snippet of an <c>inventor_eval_csharp</c> call with no run, before the user is asked to allow it.
	/// </summary>
	/// <remarks>
	/// 	In Claude Desktop the model does not see the result of a call that the panel ran, so a snippet that does not
	/// 	compile cost the user a click and a message, and the model learned nothing. The add-in keeps the compiled
	/// 	snippet, so the run after the answer does not compile again. When the add-in cannot compile (ex. it is older
	/// 	than <see cref="BridgeOperations.CompileCSharp"/>, or Inventor is not running), the call is asked as before.
	/// </remarks>
	/// <returns>
	/// 	The compile errors as the result of the call, or null when the call can go on to the question.
	/// </returns>
	internal static async Task<CallToolResult?> CompileFailureAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
	{
		if (string.Equals(context.Params?.Name, EvalCSharpTool, StringComparison.Ordinal) is false
			|| context.Params!.Arguments?.TryGetValue("code", out JsonElement code) is not true
			|| code.ValueKind is not JsonValueKind.String
			|| context.Services?.GetService<BridgeClient>() is not { } bridge)
		{
			return null;
		}

		Contracts.Models.ExecutionResult result;

		try
		{
			result = await bridge.InvokeAsync<Contracts.Models.ExecutionResult>(
				BridgeOperations.CompileCSharp,
				new ExecuteRequest(ScriptPrelude.Apply(code.GetString()!), null, false),
				cancellationToken).ConfigureAwait(false);
		}
		catch (InventorBridgeException)
		{
			return null;
		}

		if (result.Succeeded)
			return null;

		if (context.Services.GetService<ApiReferenceService>() is { } apiReference)
			result = DiagnosticHints.Improve(result, apiReference, bridge.EffectiveReleaseYear);

		return new CallToolResult
		{
			Content = [new TextContentBlock { Text = JsonSerializer.Serialize(result, ToolPipeline.ResultSerializerOptions) }],
			IsError = true
		};
	}

	/// <summary>
	/// 	Adds the state of the target document and the project to a result that failed with only E_FAIL.
	/// </summary>
	/// <remarks>
	/// 	E_FAIL gives no cause, and the common one is a document that is not modifiable, ex. in a library path.
	/// 	One more bridge call, only after such a failure.
	/// </remarks>
	private static async Task<Contracts.Models.ExecutionResult> AddFailureContextAsync(
		BridgeClient bridge,
		Contracts.Models.ExecutionResult result,
		string? documentName,
		CancellationToken cancellationToken)
	{
		if (DiagnosticHints.IsUnspecifiedComFailure(result) is false)
			return result;

		JsonElement state;

		try
		{
			state = await ReadSessionStateAsync(bridge, documentName, cancellationToken).ConfigureAwait(false);
		}
		catch (InventorBridgeException)
		{
			return result;
		}

		if (state.TryGetProperty("project", out JsonElement project) is false)
			return result;

		string target = "no document";

		if (state.GetProperty("documents").EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } document)
		{
			target = $"'{document.GetProperty("name").GetString()}' isModifiable={document.GetProperty("isModifiable").GetBoolean()}, " +
				$"readOnlyFile={document.GetProperty("readOnlyFile").GetBoolean()}, " +
				$"library={document.GetProperty("library").GetString() ?? "none"}";
		}

		string context = $"CONTEXT: this COM error gives no cause. The target document: {target}. " +
			$"Project '{project.GetProperty("file").GetString()}', workspace '{project.GetProperty("workspace").GetString()}'. " +
			"A write to a document that is not modifiable (ex. in a library path, read-only, or checked in to Vault) fails with E_FAIL. " +
			"Other causes: an object that is no longer valid, or an argument that the member does not accept.";

		return result with { Output = [.. result.Output, context] };
	}

	/// <summary>
	/// 	Runs a call with iLogic rules turned off, and turns them back on after it.
	/// </summary>
	/// <remarks>
	/// 	Three bridge calls, not one snippet with a finally block: the model's snippet can declare methods and return at
	/// 	the top level, which a wrapping try block would break. The restore runs after a failed snippet too.
	/// 	A dialog that blocks the snippet also blocks the restore, and the snippet goes on after a person closes it. So a
	/// 	restore that cannot run is owed by the bridge, which runs it before its next call
	/// 	(<see cref="BridgeClient.OweILogicRulesRestore"/>), and the result says so, also when it is a bridge error.
	/// </remarks>
	private static async Task<object> WithRulesSuppressedAsync<TResult>(
		BridgeClient bridge,
		bool suppressRules,
		Func<Task<TResult>> work,
		CancellationToken cancellationToken)
	{
		if (suppressRules is false)
			return (await work().ConfigureAwait(false))!;

		JsonElement before = await RunJsonSnippetAsync(bridge, """
			dynamic automation = ILogicAutomation();
			bool previous = (bool)automation.RulesEnabled;
			automation.RulesEnabled = false;
			return System.Text.Json.JsonSerializer.Serialize(new { previous });
			""", cancellationToken).ConfigureAwait(false);

		if (before.TryGetProperty("previous", out JsonElement previousElement) is false)
			return new { error = BridgeErrorCodes.ExecutionFailed, message = "Could not turn the iLogic rules off, so the snippet did not run.", detail = before };

		bool previous = previousElement.GetBoolean();
		object? result;

		try
		{
			result = await work().ConfigureAwait(false);
		}
		catch (InventorBridgeException exception)
		{
			string? problem = await RestoreILogicRulesAsync(bridge, previous).ConfigureAwait(false);

			if (problem is null)
				throw;

			throw new InventorBridgeException(exception.Code, $"{exception.Message}\r\n{problem}", exception.Detail);
		}
		catch
		{
			_ = await RestoreILogicRulesAsync(bridge, previous).ConfigureAwait(false);

			throw;
		}

		string? restoreProblem = await RestoreILogicRulesAsync(bridge, previous).ConfigureAwait(false);

		return restoreProblem is null
			? new { result, rulesSuppressed = true, rulesEnabledNow = previous }
			: new { result, rulesSuppressed = true, warning = restoreProblem };
	}

	/// <summary>
	/// 	Turns the iLogic rules back on after <see cref="WithRulesSuppressedAsync"/>, or makes the bridge owe it.
	/// </summary>
	/// <returns>
	/// 	Null when the rules are as they were before the call, or the text that tells the model they are still off.
	/// </returns>
	private static async Task<string?> RestoreILogicRulesAsync(BridgeClient bridge, bool previous)
	{
		// The rules were off before the call, so they are as they were.
		if (previous is false)
			return null;

		string cause;

		try
		{
			JsonElement restored = await RunJsonSnippetAsync(bridge, BridgeClient.RestoreILogicRulesSnippet, CancellationToken.None).ConfigureAwait(false);

			if (restored.TryGetProperty("rulesEnabled", out JsonElement enabled) && enabled.GetBoolean())
				return null;

			cause = restored.TryGetProperty("message", out JsonElement message) ? message.GetString() ?? "no message" : "no message";
		}
		catch (InventorBridgeException exception)
		{
			cause = exception.Message.Split('\n')[0].TrimEnd('\r');
		}

		bridge.OweILogicRulesRestore();

		return $"iLogic rules are still turned off, because the server could not turn them back on ({cause}). The server " +
			"turns them back on when Inventor answers a call that hangs, or before its next call to Inventor. Tell the user that rules do not run until then.";
	}

	[McpServerTool(Name = "inventor_run_ilogic", Title = "Run iLogic code", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
	[Description("""
		Runs an iLogic rule body, written in VB.NET, against a document. The rule is added temporarily, run, and removed,
		so nothing is left behind in the document.

		Use this when the work is naturally an iLogic rule, ex. driving parameters and using iLogic helpers such as
		Parameter, iProperties or Component. Use inventor_eval_csharp when you need the raw Inventor API.

		Parameter("Name") reads and sets a number in the document's units (Document.UnitsOfMeasure.LengthUnits, ex.
		inches in the default template), not in the parameter's units and not in centimeters. Read the document's units
		first, or set an expression with its unit, ex. Parameter.Param("Width").Expression = "50 mm".

		This executes arbitrary code in the user's CAD session and is audited and guarded the same way as
		inventor_eval_csharp. Keep each call under 10 s.

		Give ruleName instead of code to run a rule that the document already has. Nothing can stop a rule that runs
		on the main thread, so a long rule can only be reported after it returns.
		""")]
	public static Task<object> RunILogicAsync(
		BridgeClient bridge,
		[Description("The iLogic rule body, in VB.NET. Omit when ruleName is given.")] string? code = null,
		[Description("A display name, a full path, or a full document name (the path with the model state) of an open document. Omit for the active document: during an edit in place, that is the document in edit.")] string? documentName = null,
		[Description("Leave false. When the document has unsaved changes that no tool call made (ex. the user's own edits), the server asks the user and runs the call again if the user allows it. Set true only after the user agrees in the chat, for a client where the server cannot ask.")] bool allowUnsavedChanges = false,
		[Description("The name of a rule in the document to run, in place of code.")] string? ruleName = null,
		CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(code) == string.IsNullOrWhiteSpace(ruleName))
			return Task.FromResult<object>(new { error = "invalid-arguments", message = "Give code to run a rule body, or ruleName to run a rule of the document. Not both." });

		if (ruleName is null)
		{
			return SafeAsync(() => bridge.InvokeAsync<Contracts.Models.ExecutionResult>(
				BridgeOperations.RunILogic,
				new ExecuteRequest(code!, documentName, allowUnsavedChanges),
				cancellationToken));
		}

		return SafeAsync(async () => await RunJsonSnippetAsync(bridge, ToolDocument + $$"""
			Document document = ToolDocument();
			string ruleName = {{CSharpLiteral.String(ruleName)}};
			if (ILogicRuleText(document, ruleName) is null)
				throw new ArgumentException($"'{document.DisplayName}' has no rule named '{ruleName}'. Call inventor_ilogic_rules for the names.");
			System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
			RunILogicRule(document, ruleName);
			return System.Text.Json.JsonSerializer.Serialize(new { document = document.DisplayName, rule = ruleName, ruleMilliseconds = stopwatch.ElapsedMilliseconds, dirty = document.Dirty });
			""", cancellationToken, documentName, allowOpen: false, allowUnsavedChanges).ConfigureAwait(false));
	}

	[McpServerTool(Name = "inventor_api_lookup", Title = "Search the Inventor API reference", ReadOnly = true, OpenWorld = false)]
	[Description("""
		Searches Autodesk's own documentation for the Inventor API: types, methods, properties, events and fields, with
		their summaries. Use it before writing a snippet for inventor_eval_csharp, to confirm a member exists and what it
		is called.

		Query by type name, member name, or 'Type.Member', ex. 'ExtrudeFeatures', 'AddByDistanceExtent', or
		'HoleFeatures.AddDrilledByThroughAllExtent'. Reads the documentation that Inventor installs, so it works with
		Inventor closed.

		Answers for the connected Inventor release once inventor_session has been called, and for the newest
		installed release before that. Pass inventorRelease to ask about a different installed one. A release that is not
		installed gives the error documentation-not-found, never an answer from another release.
		""")]
	public static object ApiLookup(
		ApiReferenceService apiReference,
		BridgeClient bridge,
		[Description("Type name, member name, or 'Type.Member'.")] string query,
		[Description("Restrict to one of: type, method, property, event, field. Omit for all kinds.")] string? kind = null,
		[Description("Maximum members to return. Default 20.")] int maxResults = 20,
		[Description("Inventor release to answer for, ex. 2025. Omit to follow the connected session.")] int? inventorRelease = null)
	{
		int? release = inventorRelease ?? bridge.EffectiveReleaseYear;

		// An empty list means that no member matches, so a release with no documentation needs its own answer.
		if (apiReference.ResolveReleaseYear(release) is null)
		{
			IReadOnlyList<int> installedReleases = apiReference.InstalledReleases();

			return new
			{
				error = "documentation-not-found",
				message = (release is int year ? $"This PC has no API documentation of Inventor {year}, because that release is not installed, or has no documentation file. " : "This PC has no API documentation, because no supported Inventor with a documentation file is installed. ")
					+ "Nothing was searched, so this does not mean that the member does not exist. "
					+ (installedReleases.Count > 0 ? "Pass one of installedReleases in inventorRelease to search it, and tell the user that its members can be different." : "Tell the user."),
				installedReleases
			};
		}

		return apiReference.Search(query, kind, maxResults <= 0 ? 20 : maxResults, release);
	}
}
