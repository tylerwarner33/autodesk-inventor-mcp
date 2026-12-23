namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Tells if a person can answer a question in the client that started this server.
/// </summary>
/// <remarks>
/// 	A run with no person (ex. <c>claude -p</c>) and Esc both answer a question with cancel, and both declare elicitation.
/// 	The variable is not documented, so a value that is not known means that a person can be there.
/// 	See <c>.agents/rules/hidden-inventor.md</c>, "How a run with no person differs".
/// </remarks>
/// <param name="entrypoint">
/// 	The value of <see cref="EntrypointVariable"/>, or null when the client does not set it.
/// </param>
/// <param name="noPersonLimit">
/// 	The longest time of an answer that no person gave. Null for the default. Only a test passes it.
/// </param>
internal sealed class ClientSession(string? entrypoint, TimeSpan? noPersonLimit = null)
{
	/// <summary>
	/// 	The variable in which Claude Code tells how it was started.
	/// </summary>
	public const string EntrypointVariable = "CLAUDE_CODE_ENTRYPOINT";

	/// <summary>
	/// 	The value of the variable for <c>claude -p</c>.
	/// </summary>
	private const string PrintModeEntrypoint = "sdk-cli";

	/// <summary>
	/// 	A client with no dialog answers at once. A person must first see the question.
	/// </summary>
	private static readonly TimeSpan _defaultNoPersonLimit = TimeSpan.FromMilliseconds(500);

	private readonly TimeSpan _noPersonLimit = noPersonLimit ?? _defaultNoPersonLimit;

	/// <summary>
	/// 	True when the client says that it runs with no dialog.
	/// </summary>
	/// <remarks>
	/// 	An interactive session that a <c>claude -p</c> run starts inherits the value. So this alone must not start an
	/// 	Inventor after a question that a person can have closed: use <see cref="ClosedWithNoPerson"/>.
	/// </remarks>
	public bool IsPrintMode { get; } = string.Equals(entrypoint, PrintModeEntrypoint, StringComparison.Ordinal);

	/// <summary>
	/// 	True when no person closed a question that the client canceled.
	/// </summary>
	/// <param name="elapsed">
	/// 	The time between the question and the answer.
	/// </param>
	/// <returns>
	/// 	True only when the client runs with no dialog and answered faster than a person can.
	/// </returns>
	public bool ClosedWithNoPerson(TimeSpan elapsed) => IsPrintMode && elapsed < _noPersonLimit;
}
