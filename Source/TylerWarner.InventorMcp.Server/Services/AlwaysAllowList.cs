using System.Text;
using System.Text.Json;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	The write tools that the user answered "Always allow" for: the key <c>alwaysAllowTools</c> of the user's own
/// 	<c>ToolSettings.json</c>.
/// </summary>
/// <remarks>
/// 	Only the answer of the user writes the list: the panel (through <c>inventor_confirm</c>, which the model cannot
/// 	call) and the question in Claude Code. A change keeps the comments and the other keys of the file.
/// 	A snippet that the user allowed runs as the user, so it can also write the file. So a process trusts only the
/// 	entries that the file had at start, and the entries that an answer of the user added while it runs: in this process,
/// 	or in the process of the panel with a grant (see <see cref="PendingConfirmations.HasGrant"/>). Another change of the
/// 	file applies after the next start, when a person restarts the client. Each check still reads the file again, so a
/// 	name that the user removes asks again at once.
/// 	See <c>Docs/Tools.md</c>, "Limit what a model can do".
/// </remarks>
/// <param name="filePath">
/// 	The user's own settings file, <see cref="SafetySettings.LocalFilePath"/>. Only a test passes another path.
/// </param>
/// <param name="settings">
/// 	The settings that the server read at start. They tell if the list applies, and which entries this process trusts.
/// </param>
/// <param name="confirmations">
/// 	The pending calls of the panel, for the grants of the process of the panel. Null when the client shows no panel, or
/// 	in a test.
/// </param>
internal sealed class AlwaysAllowList(string filePath, SafetySettings settings, PendingConfirmations? confirmations = null)
{
	/// <summary>
	/// 	The name of the lock that each server process holds while it writes the file.
	/// </summary>
	private const string WriteLockName = @"Local\TylerWarner.InventorMcp.ToolSettings";

	private const int WriteAttempts = 3;

	private static readonly JsonReaderOptions _readerOptions = new()
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true
	};

	private static readonly byte[] _byteOrderMark = [0xEF, 0xBB, 0xBF];

	private readonly Lock _gate = new();

	private readonly HashSet<string> _trustedTools = new(settings.AlwaysAllowTools, StringComparer.Ordinal);

	private bool _trustedUnsavedChanges = settings.AlwaysAllowUnsavedChanges;

	/// <summary>
	/// 	The tool that throws away the unsaved changes when a call has <c>allowUnsavedChanges</c>. Such a call always asks,
	/// 	also when the list names the tool.
	/// </summary>
	public const string DiscardsUnsavedChangesTool = "inventor_close_documents";

	/// <summary>
	/// 	The file that holds the list.
	/// </summary>
	public string FilePath { get; } = filePath;

	/// <summary>
	/// 	Says if the user can answer "Always allow" for a tool.
	/// </summary>
	/// <param name="tool">
	/// 	The name of the tool.
	/// </param>
	/// <param name="removesUnsavedGuard">
	/// 	True for a call with <c>allowUnsavedChanges</c>. For <see cref="DiscardsUnsavedChangesTool"/> such a call loses the
	/// 	unsaved changes, so it always asks. For each other tool it only lets the call work on a document with unsaved
	/// 	changes, and the answer for the tool covers it.
	/// </param>
	/// <returns>
	/// 	True when the settings let the list apply, and the call does not throw away unsaved changes.
	/// </returns>
	public bool CanAllow(string tool, bool removesUnsavedGuard) =>
		settings.CanAlwaysAllow && (removesUnsavedGuard && tool == DiscardsUnsavedChangesTool) is false;

	/// <summary>
	/// 	Says if a call runs with no question.
	/// </summary>
	/// <param name="tool">
	/// 	The name of the tool.
	/// </param>
	/// <param name="removesUnsavedGuard">
	/// 	True for a call with <c>allowUnsavedChanges</c>.
	/// </param>
	/// <returns>
	/// 	True when <see cref="CanAllow"/> is true, the list names the tool, and this process trusts that entry. A file that
	/// 	the server cannot read or that is not correct gives false, so the call asks.
	/// </returns>
	public bool Allows(string tool, bool removesUnsavedGuard)
	{
		if (CanAllow(tool, removesUnsavedGuard) is false || Read() is not { } tools)
			return false;

		if (tools.Contains(tool, StringComparer.Ordinal) is false)
		{
			// The user removed the name, so a later entry needs an answer again.
			lock (_gate)
				_ = _trustedTools.Remove(tool);

			return false;
		}

		lock (_gate)
		{
			if (_trustedTools.Contains(tool))
				return true;
		}

		if (confirmations?.HasGrant(tool, PendingConfirmations.WriteKind) is not true)
			return false;

		lock (_gate)
			_ = _trustedTools.Add(tool);

		return true;
	}

	/// <summary>
	/// 	Adds a tool to the list in the user's file. Makes the file when it does not exist.
	/// </summary>
	/// <param name="tool">
	/// 	The name of the tool.
	/// </param>
	/// <returns>
	/// 	Null when the list names the tool now, or why the server did not change the file.
	/// </returns>
	public string? Add(string tool)
	{
		if (CanAllow(tool, removesUnsavedGuard: false) is false)
			return $"The settings do not let {tool} run with no question, so the server did not change {SafetySettings.LocalFileDisplayPath}.";

		string? problem = WriteKey(SafetySettings.AlwaysAllowKey, text =>
		{
			if (text is null)
				return (true, ListText([.. settings.DefaultAlwaysAllowTools.Where(name => name != tool), tool]));

			if (SafetySettings.TryReadAlwaysAllow(text, out IReadOnlyList<string>? current) is false)
				return (false, null);

			List<string> tools = [.. current ?? settings.DefaultAlwaysAllowTools];

			if (tools.Contains(tool, StringComparer.Ordinal))
				return (true, null);

			tools.Add(tool);

			return (true, ListText(tools));
		});

		// The answer of the user added the entry, so this process trusts it.
		if (problem is null)
		{
			lock (_gate)
				_ = _trustedTools.Add(tool);
		}

		return problem;
	}

	/// <summary>
	/// 	True when the user can answer "Always allow" for a change of a document with unsaved changes of the user.
	/// </summary>
	public bool CanAllowUnsavedChanges => settings.CanAlwaysAllow;

	/// <summary>
	/// 	Says if a call may change a document with unsaved changes of the user with no question, for each tool.
	/// </summary>
	/// <returns>
	/// 	True when <see cref="CanAllowUnsavedChanges"/> is true, the file sets the key to true, and this process trusts that
	/// 	value. A file that the server cannot read or that is not correct gives false, so the call asks.
	/// </returns>
	public bool AllowsUnsavedChanges()
	{
		if (CanAllowUnsavedChanges is false)
			return false;

		if (ReadUnsavedChanges() is not true)
		{
			lock (_gate)
				_trustedUnsavedChanges = false;

			return false;
		}

		lock (_gate)
		{
			if (_trustedUnsavedChanges)
				return true;
		}

		if (confirmations?.HasGrant(tool: null, PendingConfirmations.UnsavedChangesKind) is not true)
			return false;

		lock (_gate)
			_trustedUnsavedChanges = true;

		return true;
	}

	/// <summary>
	/// 	Sets <see cref="SafetySettings.AlwaysAllowUnsavedChangesKey"/> to true in the user's file. Makes the file when it
	/// 	does not exist.
	/// </summary>
	/// <returns>
	/// 	Null when the key is true now, or why the server did not change the file.
	/// </returns>
	public string? AllowUnsavedChanges()
	{
		if (CanAllowUnsavedChanges is false)
			return $"The settings do not let a call change a document with your unsaved changes with no question, so the server did not change {SafetySettings.LocalFileDisplayPath}.";

		string? problem = WriteKey(SafetySettings.AlwaysAllowUnsavedChangesKey, static text =>
			text is null ? (true, "true")
			: SafetySettings.TryReadAlwaysAllowUnsavedChanges(text, out bool? current) is false ? (false, null)
			: (true, current is true ? null : "true"));

		if (problem is null)
		{
			lock (_gate)
				_trustedUnsavedChanges = true;
		}

		return problem;
	}

	/// <summary>
	/// 	Sets <see cref="SafetySettings.StartModeKey"/> in the user's file, for "Remember my choice". Makes the file when it
	/// 	does not exist.
	/// </summary>
	/// <remarks>
	/// 	The mode is a preference, not a permission, so the settings that turn "Always allow" off do not stop it. Only the
	/// 	answer of the user calls it: the question of <c>inventor_start</c>, and the panel through
	/// 	<c>inventor_choose_start</c>, which the model cannot call.
	/// </remarks>
	/// <param name="mode">
	/// 	<see cref="StartMode.Visible"/> or <see cref="StartMode.Hidden"/>.
	/// </param>
	/// <returns>
	/// 	Null when the file holds the mode now, or why the server did not change the file.
	/// </returns>
	public string? SaveStartMode(string mode)
	{
		if (mode is not (StartMode.Visible or StartMode.Hidden))
			return $"\"{mode}\" is not a mode to remember. Nothing was saved.";

		return WriteKey(SafetySettings.StartModeKey, text =>
			text is null ? (true, $"\"{mode}\"")
			: SafetySettings.TryReadStartMode(text, out string? current) is false ? (false, null)
			: (true, current == mode ? null : $"\"{mode}\""));
	}

	/// <summary>
	/// 	Writes one key of the user's file, and keeps the comments and the other keys.
	/// </summary>
	/// <param name="key">
	/// 	The key.
	/// </param>
	/// <param name="valueFor">
	/// 	Gives the new value as JSON from the text of the file (null when there is no file): false when the file is not
	/// 	correct, and a null value when the file needs no change.
	/// </param>
	/// <returns>
	/// 	Null when the file holds the value now, or why the server did not change the file.
	/// </returns>
	private string? WriteKey(string key, Func<string?, (bool Correct, string? Value)> valueFor)
	{
		try
		{
			// The process of the panel and a Claude Code session can answer at the same time.
			using Mutex writeLock = new(initiallyOwned: false, WriteLockName);

			try
			{
				_ = writeLock.WaitOne(TimeSpan.FromSeconds(10));
			}
			catch (AbandonedMutexException)
			{
				// A process stopped while it held the lock. This process holds it now.
			}

			try
			{
				string target = TargetPath();

				for (int attempt = 1; attempt <= WriteAttempts; attempt++)
				{
					(string? problem, bool written) = TryWriteKey(target, key, valueFor);

					if (problem is not null)
						return problem;

					if (written)
						return null;
				}

				return $"{SafetySettings.LocalFileDisplayPath} changed while the server wrote it, so the server did not change it. Answer again.";
			}
			finally
			{
				try
				{
					writeLock.ReleaseMutex();
				}
				catch (ApplicationException)
				{
					// The wait timed out, so this process does not hold the lock.
				}
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
		{
			return $"The server could not change {SafetySettings.LocalFileDisplayPath}: {SafetySettings.WithoutUserPath(exception.Message)}";
		}
	}

	/// <summary>
	/// 	Reads the file, puts the value in, and writes it, when nobody changed the file in the meantime.
	/// </summary>
	/// <returns>
	/// 	A problem, or <c>Written</c> false when another program changed the file, so the caller tries again.
	/// </returns>
	private static (string? Problem, bool Written) TryWriteKey(string target, string key, Func<string?, (bool Correct, string? Value)> valueFor)
	{
		string updated;
		DateTime? stamp = null;

		if (File.Exists(target))
		{
			stamp = File.GetLastWriteTimeUtc(target);
			byte[] bytes = File.ReadAllBytes(target);
			bool byteOrderMark = bytes.AsSpan().StartsWith(_byteOrderMark);
			byte[] json = byteOrderMark ? bytes[_byteOrderMark.Length..] : bytes;
			string text = Encoding.UTF8.GetString(json);
			(bool correct, string? value) = valueFor(text);

			if (correct is false)
				return ($"{SafetySettings.LocalFileDisplayPath} is not correct, so the server did not change it. Fix the file, then restart Claude.", false);

			if (value is null)
				return (null, true);

			updated = Splice(json, key, value, text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");

			if (byteOrderMark)
				updated = "\uFEFF" + updated;
		}
		else
		{
			(_, string? value) = valueFor(null);

			if (value is null)
				return (null, true);

			updated =
				"// Your own TylerWarner Inventor MCP settings. Each key replaces the same key of the shared default.\n" +
				$"// The \"Always allow\" answers write \"{SafetySettings.AlwaysAllowKey}\" and \"{SafetySettings.AlwaysAllowUnsavedChangesKey}\". Remove a name, or set false, to be asked again.\n" +
				$"// \"Remember my choice\" writes \"{SafetySettings.StartModeKey}\". Set it to \"{StartMode.Ask}\" to be asked again.\n" +
				$"{{\n\t\"{key}\": {value}\n}}\n";
		}

		return (null, Write(target, updated, stamp));
	}

	/// <summary>
	/// 	The file to write: the target of the settings file when it is a link, so the link stays.
	/// </summary>
	private string TargetPath()
	{
		FileInfo file = new(FilePath);

		return file.Exists && file.LinkTarget is not null
			? file.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? FilePath
			: FilePath;
	}

	private bool? ReadUnsavedChanges()
	{
		try
		{
			if (File.Exists(FilePath) is false)
				return settings.DefaultAlwaysAllowUnsavedChanges;

			return SafetySettings.TryReadAlwaysAllowUnsavedChanges(File.ReadAllText(FilePath), out bool? allow)
				? allow ?? settings.DefaultAlwaysAllowUnsavedChanges
				: null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>
	/// 	Reads the list from the file, or from the embedded default when the file has no list.
	/// </summary>
	/// <returns>
	/// 	The list, or null when the file cannot be read or is not correct.
	/// </returns>
	private IReadOnlyList<string>? Read()
	{
		try
		{
			if (File.Exists(FilePath) is false)
				return settings.DefaultAlwaysAllowTools;

			return SafetySettings.TryReadAlwaysAllow(File.ReadAllText(FilePath), out IReadOnlyList<string>? tools)
				? tools ?? settings.DefaultAlwaysAllowTools
				: null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>
	/// 	Writes the text to a file next to the target, then moves it over the target, so a reader never sees half a file.
	/// </summary>
	/// <param name="target">
	/// 	The file to write.
	/// </param>
	/// <param name="text">
	/// 	The new text.
	/// </param>
	/// <param name="stamp">
	/// 	The time of the last write of the file that the server read, or null when there was no file.
	/// </param>
	/// <returns>
	/// 	False when another program changed the file after the server read it. The file then stays as it is.
	/// </returns>
	private static bool Write(string target, string text, DateTime? stamp)
	{
		string folder = Path.GetDirectoryName(target)!;
		_ = Directory.CreateDirectory(folder);

		string temporary = Path.Combine(folder, $"{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");

		try
		{
			File.WriteAllText(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

			// An editor of the user can save the file between the read and this move.
			if ((stamp is null ? File.Exists(target) : File.GetLastWriteTimeUtc(target) != stamp) is true)
				return false;

			File.Move(temporary, target, overwrite: true);

			return true;
		}
		finally
		{
			File.Delete(temporary);
		}
	}

	private static string ListText(IEnumerable<string> tools) => $"[{string.Join(", ", tools.Select(static tool => $"\"{tool}\""))}]";

	/// <summary>
	/// 	Puts a value into the text of the file: in place of the old value of the key, or as a new key after the last key.
	/// </summary>
	/// <param name="json">
	/// 	The UTF-8 text of the file, with no byte order mark. It holds one correct JSON object.
	/// </param>
	/// <param name="key">
	/// 	The key.
	/// </param>
	/// <param name="list">
	/// 	The new value, as JSON.
	/// </param>
	/// <param name="newLine">
	/// 	The line break that the file uses.
	/// </param>
	/// <returns>
	/// 	The new text.
	/// </returns>
	private static string Splice(byte[] json, string key, string list, string newLine)
	{
		Utf8JsonReader reader = new(json, _readerOptions);
		long objectStart = -1;
		long lastValueEnd = -1;
		long listStart = -1;
		long listEnd = -1;

		while (reader.Read())
		{
			if (reader.CurrentDepth == 0 && reader.TokenType is JsonTokenType.StartObject)
			{
				objectStart = reader.BytesConsumed;
				continue;
			}

			if (reader.CurrentDepth != 1 || reader.TokenType is not JsonTokenType.PropertyName)
				continue;

			bool isList = reader.ValueTextEquals(key);
			_ = reader.Read();
			long start = reader.TokenStartIndex;
			reader.Skip();
			long end = reader.BytesConsumed;

			if (isList)
			{
				listStart = start;
				listEnd = end;
			}

			lastValueEnd = end;
		}

		string head;
		string tail;
		string insert;

		if (listStart >= 0)
		{
			head = Encoding.UTF8.GetString(json, 0, (int)listStart);
			tail = Encoding.UTF8.GetString(json, (int)listEnd, json.Length - (int)listEnd);
			insert = list;
		}
		else if (lastValueEnd >= 0)
		{
			head = Encoding.UTF8.GetString(json, 0, (int)lastValueEnd);
			tail = Encoding.UTF8.GetString(json, (int)lastValueEnd, json.Length - (int)lastValueEnd);
			insert = $",{newLine}\t\"{key}\": {list}";
		}
		else
		{
			head = Encoding.UTF8.GetString(json, 0, (int)objectStart);
			tail = Encoding.UTF8.GetString(json, (int)objectStart, json.Length - (int)objectStart);
			insert = $"{newLine}\t\"{key}\": {list}{newLine}";
		}

		return head + insert + tail;
	}
}
