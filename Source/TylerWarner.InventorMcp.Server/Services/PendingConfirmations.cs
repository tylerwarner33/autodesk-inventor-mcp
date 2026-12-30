using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using TylerWarner.InventorMcp.Contracts;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	The write calls that wait for the user's answer in a confirmation panel, and the "Always allow" answers that the
/// 	user gave in a panel.
/// </summary>
/// <remarks>
/// 	Claude Desktop starts the server two times: one process gets the model's calls and the other gets the panel's
/// 	calls. So a pending call is a file that both processes see, not an entry in memory.
/// 	The token is a random value of 256 bits that only this process and the panel know. The file name is a hash of the
/// 	token, so a program that lists the folder cannot learn a token. A token works one time only: the first process that
/// 	moves the file away owns it. A token expires after <see cref="Lifetime"/>.
/// 	The digest binds the answer to the call that the panel showed: a call that changed on disk does not run.
/// 	A grant records an "Always allow" answer, with its token, so the process of the model trusts the new entry in the
/// 	settings file (see <see cref="AlwaysAllowList"/>). Only the token holder can write a grant that this process accepts.
/// 	The same rule applies to an approval, which lets the process of the model run a call one time, and to the record of
/// 	an Inventor that did not respond.
/// 	No file holds the token. A record holds a code that only the token can make, because a snippet that the user allowed
/// 	one time can read each file.
/// 	An answer record tells a panel that shows again (see <see cref="StateOf"/>) what the user answered. It only changes
/// 	what the panel shows: no call runs because of it.
/// 	See <c>Docs/Tool-Settings.md</c>, "How the client asks you".
/// </remarks>
/// <param name="folder">
/// 	The folder of the pending calls.
/// </param>
/// <param name="time">
/// 	The clock, for the expiry.
/// </param>
internal sealed class PendingConfirmations(string folder, TimeProvider time)
{
	/// <summary>
	/// 	How long the user has to answer.
	/// </summary>
	public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

	/// <summary>
	/// 	The kind of a call that waits for the user to allow a write tool.
	/// </summary>
	public const string WriteKind = "write";

	/// <summary>
	/// 	The kind of a call that waits for the user to allow a change of a document with unsaved changes of the user.
	/// 	Its arguments already have <c>allowUnsavedChanges</c>.
	/// </summary>
	public const string UnsavedChangesKind = "unsaved-changes";

	/// <summary>
	/// 	The kind of a question about how <c>inventor_start</c> starts Inventor. It runs no call: <c>inventor_confirm</c>
	/// 	refuses it, and only <c>inventor_choose_start</c> takes it.
	/// </summary>
	public const string StartModeKind = "start-mode";

	/// <summary>
	/// 	How long a panel that shows again can show the answer of the user.
	/// </summary>
	public static readonly TimeSpan AnswerLifetime = TimeSpan.FromDays(30);

	/// <summary>
	/// 	How long this process accepts a record with a token that it gave.
	/// </summary>
	/// <remarks>
	/// 	The user has <see cref="Lifetime"/> to answer, the panel waits 1 hour for the call (<c>ConfirmedCallTimeout</c> in
	/// 	<c>panel.ts</c>), and the user then has <see cref="Lifetime"/> to end an Inventor that hangs.
	/// </remarks>
	public static readonly TimeSpan TokenLifetime = Lifetime + TimeSpan.FromHours(1) + Lifetime;

	/// <summary>
	/// 	The hexadecimal characters of a token, which are the 256 bits of an HMAC-SHA256 key.
	/// </summary>
	private const int TokenLength = 64;

	private const string Extension = ".json";

	private const string AnswerExtension = ".answer";

	private const string GrantExtension = ".grant";

	private const string ApprovalExtension = ".approval";

	private const string HungExtension = ".hung";

	private const string EndRequestExtension = ".end";

	private const string EndResultExtension = ".ended";

	/// <summary>
	/// 	How long a request to end an Inventor is valid. Short, because the process that owns the Inventor looks each second.
	/// </summary>
	public static readonly TimeSpan EndRequestLifetime = TimeSpan.FromSeconds(15);

	/// <summary>
	/// 	The tokens that this process gave, by the hash of the token, for the grants.
	/// </summary>
	private readonly ConcurrentDictionary<string, IssuedToken> _issued = new(StringComparer.Ordinal);

	/// <summary>
	/// 	The confirmed calls that this process runs or ran, by the hash of the token. In memory only: a file would still
	/// 	say that a call runs after the process ended.
	/// </summary>
	private readonly ConcurrentDictionary<string, ConfirmedRun> _runs = new(StringComparer.Ordinal);

	/// <summary>
	/// 	The token of the first question, by the hash of the token of a question that this process asked after it.
	/// </summary>
	private readonly ConcurrentDictionary<string, string> _firstTokens = new(StringComparer.Ordinal);

	/// <summary>
	/// 	The folder of the pending calls.
	/// </summary>
	public string Folder { get; } = folder;

	/// <summary>
	/// 	The default folder, below the folder of the server log.
	/// </summary>
	public static string DefaultFolder => Path.Combine(DataFolder.FullPath, "Confirmations");

	/// <summary>
	/// 	Stores a call and gives its token and its digest.
	/// </summary>
	/// <param name="tool">
	/// 	The tool name.
	/// </param>
	/// <param name="arguments">
	/// 	The arguments of the call.
	/// </param>
	/// <param name="releaseYear">
	/// 	The release that the session of the model uses, or null.
	/// </param>
	/// <param name="processId">
	/// 	The Inventor process that the session of the model chose, or null.
	/// </param>
	/// <param name="kind">
	/// 	<see cref="WriteKind"/>, <see cref="UnsavedChangesKind"/> or <see cref="StartModeKind"/>.
	/// </param>
	/// <param name="canEnd">
	/// 	True when this process can end the Inventor process by force (see <c>InventorTool.CanEndByForce</c>).
	/// </param>
	/// <param name="firstToken">
	/// 	The token of the question whose call led to this one, when this process runs only the calls of the panel. The
	/// 	process that gave that token accepts records with that token only (see <see cref="RequestEnd"/>).
	/// </param>
	/// <returns>
	/// 	The token, which goes only to the panel, and the digest of the call, which the panel sends back.
	/// </returns>
	public PendingToken Add(
		string tool,
		IDictionary<string, JsonElement>? arguments,
		int? releaseYear,
		int? processId,
		string kind = WriteKind,
		bool canEnd = false,
		string? firstToken = null)
	{
		_ = Directory.CreateDirectory(Folder);
		RemoveExpired();

		string token = RandomNumberGenerator.GetHexString(TokenLength, lowercase: true);
		string argumentsJson = JsonSerializer.Serialize(arguments ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal));
		string digest = DigestOf(tool, argumentsJson);

		JsonObject call = new()
		{
			["tool"] = tool,
			["arguments"] = argumentsJson,
			["releaseYear"] = releaseYear,
			["processId"] = processId,
			["kind"] = kind,
			["canEnd"] = canEnd,
			["created"] = time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture)
		};

		string hash = HashOf(token);
		File.WriteAllText(Path.Combine(Folder, hash + Extension), call.ToJsonString());
		_issued[hash] = new IssuedToken(token, tool, kind, time.GetUtcNow());

		if (firstToken is not null)
			_firstTokens[hash] = firstToken;

		return new PendingToken(token, digest);
	}

	/// <summary>
	/// 	Takes the call of a token, so the token cannot be used again.
	/// </summary>
	/// <param name="token">
	/// 	The token from the panel.
	/// </param>
	/// <param name="digest">
	/// 	The digest from the panel, of the call that the panel showed.
	/// </param>
	/// <returns>
	/// 	The call, or null when the token is not valid, was used, or expired, or when the call is not the one that the
	/// 	panel showed.
	/// </returns>
	public PendingCall? Take(string? token, string? digest)
	{
		if (IsToken(token) is false)
			return null;

		string path = Path.Combine(Folder, HashOf(token) + Extension);
		string taken = $"{path}.{Environment.ProcessId}.taken";

		try
		{
			// A move is atomic on one volume, so only one process gets the file.
			File.Move(path, taken);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}

		try
		{
			JsonNode? call = JsonNode.Parse(File.ReadAllText(taken));

			if (call?["tool"] is not JsonValue toolValue || toolValue.TryGetValue(out string? tool) is false
				|| call["arguments"] is not JsonValue argumentsValue || argumentsValue.TryGetValue(out string? argumentsJson) is false
				|| IsInTime(call) is false)
			{
				return null;
			}

			// The digest is of the text that the server stored. A call that changed on disk after the panel showed it
			// gives another digest.
			if (digest is null || CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(DigestOf(tool, argumentsJson)), Encoding.ASCII.GetBytes(digest)) is false)
				return null;

			Dictionary<string, JsonElement> arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argumentsJson) ?? [];

			return new PendingCall(
				tool,
				arguments,
				IntegerOf(call["releaseYear"]),
				IntegerOf(call["processId"]),
				call["kind"] is JsonValue kindValue && kindValue.TryGetValue(out string? kind) ? kind : WriteKind,
				call["canEnd"]?.GetValueKind() is JsonValueKind.True);
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
		{
			// A file that another program changed is not a call. Nothing runs.
			return null;
		}
		finally
		{
			File.Delete(taken);
		}
	}

	/// <summary>
	/// 	Records the answer of the user, for a panel that shows again.
	/// </summary>
	/// <param name="token">
	/// 	The token that the panel sent, after <see cref="Take"/> accepted it.
	/// </param>
	/// <param name="answer">
	/// 	The answer, as a fixed word. Never text from the call or from its result.
	/// </param>
	/// <param name="saved">
	/// 	True when the answer was also saved in the settings file.
	/// </param>
	public void RecordAnswer(string token, string answer, bool saved = false)
	{
		JsonObject record = new() { ["answer"] = answer, ["saved"] = saved };

		try
		{
			File.WriteAllText(Path.Combine(Folder, HashOf(token) + AnswerExtension), record.ToJsonString());
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The panel then shows the question as closed, with no answer. The answer itself still applies.
		}
	}

	/// <summary>
	/// 	Says if a question still waits for the user, and what the user answered.
	/// </summary>
	/// <remarks>
	/// 	A client that shows a chat again gives the panel the first result again, so the panel cannot know by itself that
	/// 	the question was answered. This method does not use the token up.
	/// </remarks>
	/// <param name="token">
	/// 	The token from the panel.
	/// </param>
	/// <returns>
	/// 	The state.
	/// </returns>
	public QuestionState StateOf(string? token)
	{
		if (IsToken(token) is false)
			return QuestionState.Closed;

		string path = Path.Combine(Folder, HashOf(token));

		if (ReadObject(path + Extension) is { } call)
			return IsInTime(call) ? QuestionState.Waiting : QuestionState.Closed;

		return ReadObject(path + AnswerExtension) is { } record && record["answer"] is JsonValue value && value.TryGetValue(out string? answer)
			? new QuestionState(IsWaiting: false, answer, record["saved"]?.GetValueKind() is JsonValueKind.True)
			: QuestionState.Closed;
	}

	/// <summary>
	/// 	Records that the confirmed call of a token starts, for a panel that shows again while it runs.
	/// </summary>
	/// <param name="token">
	/// 	The token that the panel sent, after <see cref="Take"/> accepted it.
	/// </param>
	public void StartRun(string token) => _runs[HashOf(token)] = new ConfirmedRun(time.GetUtcNow());

	/// <summary>
	/// 	Records how the confirmed call of a token ended.
	/// </summary>
	/// <param name="token">
	/// 	The token of <see cref="StartRun"/>.
	/// </param>
	/// <param name="failed">
	/// 	True when the call failed.
	/// </param>
	/// <param name="notResponding">
	/// 	The Inventor process that did not respond, or null.
	/// </param>
	/// <param name="nextQuestion">
	/// 	The question that the call led to, as JSON, for a page that did not get the result. Null for none.
	/// </param>
	public void EndRun(string token, bool failed, int? notResponding, string? nextQuestion = null)
	{
		if (_runs.TryGetValue(HashOf(token), out ConfirmedRun? run))
			_runs[HashOf(token)] = run with { Ended = time.GetUtcNow(), Failed = failed, NotResponding = notResponding, NextQuestion = nextQuestion };
	}

	/// <summary>
	/// 	The confirmed call of a token.
	/// </summary>
	/// <param name="token">
	/// 	The token from the panel.
	/// </param>
	/// <returns>
	/// 	The call, or null when this process did not run it.
	/// </returns>
	public ConfirmedRun? RunOf(string? token) =>
		token is not null && _runs.TryGetValue(HashOf(token), out ConfirmedRun? run) ? run : null;

	/// <summary>
	/// 	Gives one page of the panel the right to tell the model how the call of a token ended.
	/// </summary>
	/// <remarks>
	/// 	The host can build the panel again while the call runs, so the page that sent the answer can be gone, or two pages
	/// 	can exist. After <see cref="Lifetime"/> the message is too late to start a turn of the model.
	/// </remarks>
	/// <param name="token">
	/// 	The token from the panel.
	/// </param>
	/// <returns>
	/// 	True for the first page that asks after the end of the call.
	/// </returns>
	public bool ClaimMessage(string? token) =>
		RunOf(token) is { Ended: { } ended, MessageClaimed: false } run
		&& time.GetUtcNow() - ended <= Lifetime
		&& _runs.TryUpdate(HashOf(token!), run with { MessageClaimed = true }, run);

	/// <summary>
	/// 	Records that the user answered "Always allow" for the call of a token, so the process that gave the token trusts
	/// 	the new entry in the settings file.
	/// </summary>
	/// <param name="token">
	/// 	The token that the panel sent.
	/// </param>
	public void Grant(string token) => WriteRecord(token, GrantExtension, string.Empty);

	/// <summary>
	/// 	Says if the user answered "Always allow" in a panel for a call that this process stored.
	/// </summary>
	/// <remarks>
	/// 	A grant counts only when it was made with the token that this process gave for the same tool and kind. A program
	/// 	that writes files as the user does not know the token, so it cannot make a grant.
	/// 	The token stays, because the call of the grant can still hang (see <see cref="TakeEndRequest"/>).
	/// </remarks>
	/// <param name="tool">
	/// 	The tool, or null for any tool.
	/// </param>
	/// <param name="kind">
	/// 	<see cref="WriteKind"/> or <see cref="UnsavedChangesKind"/>.
	/// </param>
	/// <returns>
	/// 	True when a valid grant exists. The grant is used up.
	/// </returns>
	public bool HasGrant(string? tool, string kind)
	{
		foreach ((string hash, IssuedToken issued) in _issued)
		{
			if (issued.GrantUsed
				|| string.Equals(issued.Kind, kind, StringComparison.Ordinal) is false
				|| (tool is not null && string.Equals(issued.Tool, tool, StringComparison.Ordinal) is false))
			{
				continue;
			}

			if (ReadRecord(hash, issued.Token, GrantExtension) is not null
				&& TakeRecord(hash, GrantExtension)
				&& _issued.TryUpdate(hash, issued with { GrantUsed = true }, issued))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// 	Records that the user allowed the call of a token, for the process that gave the token.
	/// </summary>
	/// <remarks>
	/// 	For a call that only the process of the model can run (see <see cref="McpTools.ToolPipeline.RunsAgainAfterAnswer"/>).
	/// </remarks>
	/// <param name="token">
	/// 	The token that the panel sent, after <see cref="Take"/> accepted it.
	/// </param>
	/// <param name="tool">
	/// 	The tool that the user allowed.
	/// </param>
	/// <param name="arguments">
	/// 	The arguments that the panel showed.
	/// </param>
	public void Approve(string token, string tool, IDictionary<string, JsonElement>? arguments) => WriteRecord(
		token,
		ApprovalExtension,
		$"{ApprovalOf(tool, arguments)} {time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture)}");

	/// <summary>
	/// 	Says if the user allowed this call in a panel. The approval is used up.
	/// </summary>
	/// <param name="tool">
	/// 	The tool name.
	/// </param>
	/// <param name="arguments">
	/// 	The arguments of the call, which must be those that the panel showed.
	/// </param>
	/// <returns>
	/// 	True when the panel approved the same call not longer than <see cref="Lifetime"/> ago.
	/// </returns>
	public bool TakeApproval(string tool, IDictionary<string, JsonElement>? arguments)
	{
		string approval = ApprovalOf(tool, arguments);

		foreach ((string hash, IssuedToken issued) in _issued)
		{
			if (ReadRecord(hash, issued.Token, ApprovalExtension)?.Split(' ') is not [string approved, string text]
				|| string.Equals(approved, approval, StringComparison.Ordinal) is false)
			{
				continue;
			}

			if (TakeRecord(hash, ApprovalExtension)
				&& DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset answered)
				&& time.GetUtcNow() - answered <= Lifetime)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// 	Records that Inventor did not respond to the call of a token, for the process that gave the token.
	/// </summary>
	/// <param name="token">
	/// 	The token that the panel sent, after <see cref="Take"/> accepted it.
	/// </param>
	/// <param name="processId">
	/// 	The Inventor process.
	/// </param>
	public void RecordNotResponding(string token, int processId) =>
		WriteRecord(token, HungExtension, processId.ToString(CultureInfo.InvariantCulture));

	/// <summary>
	/// 	Says if a call that this process stored for a panel got no answer from Inventor.
	/// </summary>
	/// <remarks>
	/// 	Inventor can answer again after the record, so the caller must examine the process.
	/// </remarks>
	/// <param name="processId">
	/// 	The Inventor process.
	/// </param>
	public bool DidNotRespond(int processId) =>
		_issued.Any(entry => string.Equals(
			ReadRecord(entry.Key, entry.Value.Token, HungExtension),
			processId.ToString(CultureInfo.InvariantCulture),
			StringComparison.Ordinal));

	/// <summary>
	/// 	The token of the question that led to this one, when this process asked it after a call of the panel.
	/// </summary>
	/// <param name="token">
	/// 	The token that the panel sent, after <see cref="Take"/> accepted it.
	/// </param>
	public string? FirstTokenOf(string token) => _firstTokens.TryGetValue(HashOf(token), out string? first) ? first : null;

	/// <summary>
	/// 	Asks the process that owns an Inventor to end it, after the user clicked End Inventor.
	/// </summary>
	/// <param name="firstToken">
	/// 	The token that the owner gave (see <see cref="FirstTokenOf"/>).
	/// </param>
	/// <param name="processId">
	/// 	The Inventor process.
	/// </param>
	public void RequestEnd(string firstToken, int processId) => WriteRecord(
		firstToken,
		EndRequestExtension,
		string.Create(CultureInfo.InvariantCulture, $"{processId} {time.GetUtcNow():O}"));

	/// <summary>
	/// 	Takes a request of <see cref="RequestEnd"/> back.
	/// </summary>
	/// <returns>
	/// 	True when the owner did not take the request, so it ends nothing.
	/// </returns>
	public bool WithdrawEnd(string firstToken) => TakeRecord(HashOf(firstToken), EndRequestExtension);

	/// <summary>
	/// 	Takes a request to end an Inventor, for a token that this process gave.
	/// </summary>
	/// <returns>
	/// 	The token and the Inventor process, or null when there is no request.
	/// </returns>
	public (string Token, int ProcessId)? TakeEndRequest()
	{
		foreach ((string hash, IssuedToken issued) in _issued)
		{
			if (ReadRecord(hash, issued.Token, EndRequestExtension)?.Split(' ') is [string process, string text]
				&& TakeRecord(hash, EndRequestExtension)
				&& int.TryParse(process, NumberStyles.None, CultureInfo.InvariantCulture, out int processId)
				&& DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset asked)
				&& time.GetUtcNow() - asked <= EndRequestLifetime)
			{
				return (issued.Token, processId);
			}
		}

		return null;
	}

	/// <summary>
	/// 	Records what happened to the Inventor of <see cref="TakeEndRequest"/>, for the process of the panel.
	/// </summary>
	/// <param name="token">
	/// 	The token of the request.
	/// </param>
	/// <param name="json">
	/// 	The result of <c>inventor_stop</c>, on one line.
	/// </param>
	public void RecordEndResult(string token, string json) => WriteRecord(token, EndResultExtension, json);

	/// <summary>
	/// 	Reads the result of a request of <see cref="RequestEnd"/>.
	/// </summary>
	/// <returns>
	/// 	The JSON, or null when the owner has no result yet.
	/// </returns>
	public string? ReadEndResult(string firstToken) => ReadRecord(HashOf(firstToken), firstToken, EndResultExtension);

	/// <summary>
	/// 	Removes the files of calls that nobody answered, the grants that nobody used, and the old answers.
	/// </summary>
	public void RemoveExpired()
	{
		DateTimeOffset now = time.GetUtcNow();
		DateTime limit = now.UtcDateTime - Lifetime - Lifetime;
		DateTime answerLimit = now.UtcDateTime - AnswerLifetime;

		foreach ((string hash, IssuedToken issued) in _issued)
		{
			if (now - issued.Created > TokenLifetime)
				_ = _issued.TryRemove(hash, out _);
		}

		foreach (string hash in _firstTokens.Keys.Where(hash => _issued.ContainsKey(hash) is false))
			_ = _firstTokens.TryRemove(hash, out _);

		foreach ((string hash, ConfirmedRun run) in _runs)
		{
			if (now - run.Ended > Lifetime + Lifetime)
				_ = _runs.TryRemove(hash, out _);
		}

		if (Directory.Exists(Folder) is false)
			return;

		foreach (string file in Directory.EnumerateFiles(Folder))
		{
			try
			{
				if (File.GetLastWriteTimeUtc(file) < (file.EndsWith(AnswerExtension, StringComparison.Ordinal) ? answerLimit : limit))
					File.Delete(file);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				// Another process removes it, or holds it for a moment. The next call tries again.
			}
		}
	}

	/// <summary>
	/// 	The digest of a call, which binds the answer of the user to the tool and the arguments that the panel showed.
	/// </summary>
	/// <param name="tool">
	/// 	The tool name.
	/// </param>
	/// <param name="argumentsJson">
	/// 	The arguments as the server stored them.
	/// </param>
	/// <returns>
	/// 	The SHA-256 of the tool and the arguments, as lowercase hexadecimal.
	/// </returns>
	internal static string DigestOf(string tool, string argumentsJson) =>
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{tool}\n{argumentsJson}")));

	private static bool IsToken([NotNullWhen(true)] string? token) =>
		token is { Length: TokenLength } && token.All(char.IsAsciiHexDigitLower);

	private static string HashOf(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

	/// <summary>
	/// 	The call that an approval is for. An argument that is false or null is the same as one that is absent, and the
	/// 	order of the arguments does not count, because the model writes the call again.
	/// </summary>
	private static string ApprovalOf(string tool, IDictionary<string, JsonElement>? arguments)
	{
		SortedDictionary<string, JsonElement> given = new(StringComparer.Ordinal);

		foreach ((string name, JsonElement value) in arguments ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal))
		{
			if (value.ValueKind is not (JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined))
				given[name] = value;
		}

		return DigestOf(tool, JsonSerializer.Serialize(given));
	}

	private void WriteRecord(string token, string extension, string text)
	{
		try
		{
			_ = Directory.CreateDirectory(Folder);

			// The other process must not read a half of the record.
			string path = Path.Combine(Folder, HashOf(token) + extension);
			string written = $"{path}.{Guid.NewGuid():N}.new";
			File.WriteAllText(written, $"{CodeOf(token, extension, text)}\n{text}");
			File.Move(written, path, overwrite: true);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The process of the model then asks again, or examines Inventor itself.
		}
	}

	/// <summary>
	/// 	The code that proves that the writer of a record knows the token. The extension is in it, so the code of one kind of
	/// 	record does not work for another kind.
	/// </summary>
	private static string CodeOf(string token, string extension, string text) =>
		Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.ASCII.GetBytes(token), Encoding.UTF8.GetBytes($"{extension}\n{text}")));

	/// <summary>
	/// 	Removes a record. A move is atomic, so of two calls at the same time only one gets the record.
	/// </summary>
	private bool TakeRecord(string hash, string extension)
	{
		string path = Path.Combine(Folder, hash + extension);
		string taken = $"{path}.{Guid.NewGuid():N}.taken";

		try
		{
			File.Move(path, taken);
			File.Delete(taken);

			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>
	/// 	Reads a record that was made with the expected token, or null.
	/// </summary>
	private string? ReadRecord(string hash, string expected, string extension)
	{
		string path = Path.Combine(Folder, hash + extension);

		try
		{
			return File.Exists(path)
				&& File.ReadAllText(path).Split('\n') is [string code, string text]
				&& CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code), Encoding.ASCII.GetBytes(CodeOf(expected, extension, text)))
				? text
				: null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private bool IsInTime(JsonNode call) =>
		call["created"] is JsonValue value && value.TryGetValue(out string? text)
		&& DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset created)
		&& time.GetUtcNow() - created <= Lifetime;

	private static JsonObject? ReadObject(string path)
	{
		try
		{
			return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
		{
			return null;
		}
	}

	private static int? IntegerOf(JsonNode? node) =>
		node is JsonValue value && value.TryGetValue(out int number) ? number : null;

	private sealed record IssuedToken(string Token, string Tool, string Kind, DateTimeOffset Created, bool GrantUsed = false);
}

/// <summary>
/// 	The token and the digest of a pending call.
/// </summary>
/// <param name="Token">
/// 	The token, which goes only to the panel.
/// </param>
/// <param name="Digest">
/// 	The digest of the call, which the panel sends back with the answer.
/// </param>
internal sealed record PendingToken(string Token, string Digest);

/// <summary>
/// 	A call that the user confirmed in a panel, and that this process runs or ran.
/// </summary>
/// <param name="Started">
/// 	When the call started.
/// </param>
/// <param name="Ended">
/// 	When the call ended, or null while it runs.
/// </param>
/// <param name="Failed">
/// 	True when the call failed.
/// </param>
/// <param name="NotResponding">
/// 	The Inventor process that did not respond to the call, or null.
/// </param>
/// <param name="MessageClaimed">
/// 	True when a page of the panel took the right to tell the model.
/// </param>
/// <param name="NextQuestion">
/// 	The question that the call led to, as JSON, or null.
/// </param>
internal sealed record ConfirmedRun(DateTimeOffset Started, DateTimeOffset? Ended = null, bool Failed = false, int? NotResponding = null, bool MessageClaimed = false, string? NextQuestion = null);

/// <summary>
/// 	The state of a question that a panel shows.
/// </summary>
/// <param name="IsWaiting">
/// 	True when the user can still answer.
/// </param>
/// <param name="Answer">
/// 	The answer, or null when the question waits, expired, or has no record.
/// </param>
/// <param name="Saved">
/// 	True when the answer was also saved in the settings file.
/// </param>
internal sealed record QuestionState(bool IsWaiting, string? Answer = null, bool Saved = false)
{
	/// <summary>
	/// 	The user can still answer.
	/// </summary>
	public static QuestionState Waiting { get; } = new(IsWaiting: true);

	/// <summary>
	/// 	The question was answered with no record, or it expired.
	/// </summary>
	public static QuestionState Closed { get; } = new(IsWaiting: false);
}

/// <summary>
/// 	A write call that the user confirmed in a panel.
/// </summary>
/// <param name="Tool">
/// 	The tool name.
/// </param>
/// <param name="Arguments">
/// 	The arguments of the call.
/// </param>
/// <param name="ReleaseYear">
/// 	The release that the session of the model used, or null.
/// </param>
/// <param name="ProcessId">
/// 	The Inventor process that the session of the model chose, or null.
/// </param>
/// <param name="Kind">
/// 	<see cref="PendingConfirmations.WriteKind"/> or <see cref="PendingConfirmations.UnsavedChangesKind"/>.
/// </param>
/// <param name="CanEnd">
/// 	True when the process that stored the call can end the Inventor process by force.
/// </param>
internal sealed record PendingCall(
	string Tool,
	Dictionary<string, JsonElement> Arguments,
	int? ReleaseYear,
	int? ProcessId,
	string Kind = PendingConfirmations.WriteKind,
	bool CanEnd = false);
