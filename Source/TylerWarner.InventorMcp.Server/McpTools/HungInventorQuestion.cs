using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <summary>
/// 	The question about a hidden Inventor that does not respond, at the call that hangs: keep waiting, or end it.
/// </summary>
/// <remarks>
/// 	Only for a client that can show a form. In Claude Desktop chat, the panel of <c>inventor_stop</c> asks.
/// 	See <c>Docs/Architecture.md</c>, "A call that hangs does not wait for all time".
/// </remarks>
internal static class HungInventorQuestion
{
	/// <summary>
	/// 	The field of the question that holds the choice.
	/// </summary>
	internal const string ChoiceField = "inventor";

	/// <summary>
	/// 	The choice that ends nothing.
	/// </summary>
	internal const string WaitChoice = "wait";

	/// <summary>
	/// 	The choice that ends Inventor by force.
	/// </summary>
	internal const string EndChoice = "end";

	/// <summary>
	/// 	Asks the user one time for each call that hangs, when the server can end that Inventor.
	/// </summary>
	/// <param name="context">
	/// 	The context of the call.
	/// </param>
	/// <param name="result">
	/// 	The result of the call.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the question.
	/// </param>
	/// <returns>
	/// 	The result to return.
	/// </returns>
	public static async Task<CallToolResult> AskAsync(RequestContext<CallToolRequestParams> context, CallToolResult result, CancellationToken cancellationToken)
	{
		IServiceProvider services = context.Services!;
		BridgeClient bridge = services.GetRequiredService<BridgeClient>();

		// inventor_stop has its own question.
		if (bridge.NotRespondingProcessId is not int processId
			|| ToolPipeline.MarkFailure(result, context.Params?.Name).IsError is not true
			|| ToolPipeline.RunsAgainAfterAnswer(context.Params?.Name)
			|| ToolPipeline.CanAskUser(context.Server) is false
			|| InventorTool.CanEndByForce(services.GetRequiredService<StartedInventors>(), processId) is false
			|| bridge.TryClaimNotRespondingQuestion() is false)
		{
			return result;
		}

		return await AnswerAsync(
			result,
			processId,
			async () => await context.Server.ElicitAsync(Form(processId), cancellationToken).ConfigureAwait(false),
			() => InventorTool.EndNotRespondingAsync(
				() => bridge.NotRespondingProcessId == processId,
				services.GetRequiredService<ReleaseSelection>(),
				services.GetRequiredService<TimeProvider>(),
				processId,
				ProcessorIdleTime.ReadProcessorTime,
				cancellationToken)).ConfigureAwait(false);
	}

	/// <summary>
	/// 	Does what the user answered. Only the explicit choice ends Inventor.
	/// </summary>
	internal static async Task<CallToolResult> AnswerAsync(CallToolResult result, int processId, Func<Task<ElicitResult>> ask, Func<Task<object>> end)
	{
		ElicitResult answer;

		try
		{
			answer = await ask().ConfigureAwait(false);
		}
		catch (McpException)
		{
			return result;
		}

		bool declined = string.Equals(answer.Action, "decline", StringComparison.Ordinal);

		// Esc, and a run with no person (ex. claude -p), both send cancel. The error tells the model what to do.
		if (answer.IsAccepted is false && declined is false)
			return result;

		string? choice = answer.Content?.TryGetValue(ChoiceField, out JsonElement value) is true && value.ValueKind is JsonValueKind.String
			? value.GetString()
			: null;

		if (declined is false && string.Equals(choice, EndChoice, StringComparison.Ordinal))
		{
			return Failure(
				"Inventor did not answer the call. The server asked the user, who chose to end that Inventor. The field \"inventor\" says what happened. " +
				"The call did not finish. Tell the user, and do not ask again.",
				await end().ConfigureAwait(false));
		}

		return Failure(
			$"Inventor (process {processId}) did not answer the call. The server asked the user, who chose to keep waiting. Nothing was ended, " +
			"and the call was not canceled, so it can still change the model. Do not retry, and do not ask again now. Tell the user to say when " +
			"to continue. If they then want to end this Inventor, call inventor_stop with its processId and endNotResponding.");
	}

	private static CallToolResult Failure(string message, object? inventor = null) => new()
	{
		Content = [new TextContentBlock { Text = JsonSerializer.Serialize(new { error = BridgeErrorCodes.NotResponding, message, inventor }, ToolPipeline.ResultSerializerOptions) }],
		IsError = true
	};

	private static ElicitRequestParams Form(int processId) => new()
	{
		Message = $"The hidden Inventor (process {processId}) did not answer, and did no work for {BridgeClient.NotRespondingAfter.TotalMinutes:0} minutes. " +
			"It probably hangs. It can also wait for something (ex. a network drive). What should happen?",
		RequestedSchema = new ElicitRequestParams.RequestSchema
		{
			Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>(StringComparer.Ordinal)
			{
				[ChoiceField] = new ElicitRequestParams.TitledSingleSelectEnumSchema
				{
					Title = "Hidden Inventor",
					OneOf =
					[
						new ElicitRequestParams.EnumSchemaOption { Const = WaitChoice, Title = "Keep waiting: nothing is ended" },
						new ElicitRequestParams.EnumSchemaOption { Const = EndChoice, Title = "End Inventor: unsaved changes are lost" }
					]
				}
			},
			Required = [ChoiceField]
		}
	};
}
