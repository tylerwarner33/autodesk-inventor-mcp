using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	Reads the active project, the iLogic rule switch and the write state of each open document.
	/// </summary>
	/// <remarks>
	/// 	A snippet, so the session operation of the add-in needs no change. A document in a library path, or checked
	/// 	in to Vault, is not modifiable, and a write to it fails with only E_FAIL, so a model needs this to read the
	/// 	failure. RulesEnabled is in the result because <c>suppressRules</c> changes it for the whole session.
	/// </remarks>
	private const string SessionStateSnippet = """
		// With a documentName, the add-in resolved it to Document, and only that document is reported.
		bool only = __ONLY__;
		DesignProject project = Application.DesignProjectManager.ActiveDesignProject;
		// A project path can be relative to the folder of the .ipj, ex. .\Designs.
		string projectFolder = System.IO.Path.GetDirectoryName(project.FullFileName) ?? "";
		List<(string Name, string Path)> libraries = new();
		foreach (ProjectPath path in project.LibraryPaths)
			libraries.Add((path.Name, path.Path.Length == 0 ? "" : System.IO.Path.GetFullPath(System.IO.Path.Combine(projectFolder, path.Path))));

		string? LibraryOf(string file) =>
			libraries.Where(library => library.Path.Length > 0 && file.StartsWith(System.IO.Path.TrimEndingDirectorySeparator(library.Path) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
				.Select(library => library.Name)
				.FirstOrDefault();

		List<Document> documents = only && Document is Document target
			? new List<Document> { target }
			: Application.Documents.OfType<Document>().ToList();
		// The document of a call with no name first (the edit document during an edit in place), so a caller that needs
		// the target reads the first entry.
		if (!only && Document is Document active)
		{
			documents.Remove(active);
			documents.Insert(0, active);
		}

		Document? edit = Application.ActiveEditDocument is Document editDocument && !ReferenceEquals(editDocument, Application.ActiveDocument) ? editDocument : null;

		bool? rulesEnabled = null;
		try { rulesEnabled = (bool)ILogicAutomation().RulesEnabled; } catch (Exception) { }

		// A drawing has no model state, and can throw.
		string? ModelStateOf(Document document)
		{
			try { return document.ModelStateName is { Length: > 0 } name ? name : null; }
			catch (Exception) { return null; }
		}

		return System.Text.Json.JsonSerializer.Serialize(new
		{
			project = new
			{
				file = project.FullFileName,
				name = project.Name,
				type = project.ProjectType.ToString(),
				workspace = project.WorkspacePath,
				libraryPaths = libraries.Select(library => new { name = library.Name, path = library.Path }),
				contentCenter = project.ContentCenterPath
			},
			iLogicRulesEnabled = rulesEnabled,
			documentCount = Application.Documents.Count,
			// Only during an edit in place: the document that a tool with no documentName uses.
			activeEditDocument = edit is null ? null : new { name = edit.DisplayName, fullDocumentName = edit.FullDocumentName },
			documents = documents.Take(__MAX__).Select(document => new
			{
				name = document.DisplayName,
				path = document.FullFileName,
				// The path with the model state. Two model states of one file are two documents with different values.
				fullDocumentName = document.FullDocumentName,
				modelState = ModelStateOf(document),
				type = document.DocumentType.ToString(),
				visible = document.Views.Count > 0,
				dirty = document.Dirty,
				isModifiable = document.IsModifiable,
				readOnlyFile = document.FullFileName.Length > 0 && System.IO.File.Exists(document.FullFileName)
					&& new System.IO.FileInfo(document.FullFileName).IsReadOnly,
				library = document.FullFileName.Length > 0 ? LibraryOf(document.FullFileName) : null
			})
		});
		""";

	private const int MaxSessionDocuments = 200;

	/// <summary>
	/// 	Runs <see cref="SessionStateSnippet"/>, for every document or for one.
	/// </summary>
	private static Task<JsonElement> ReadSessionStateAsync(BridgeClient bridge, string? documentName, CancellationToken cancellationToken) =>
		RunJsonSnippetAsync(
			bridge,
			SessionStateSnippet
				.Replace("__ONLY__", string.IsNullOrWhiteSpace(documentName) ? "false" : "true", StringComparison.Ordinal)
				.Replace("__MAX__", MaxSessionDocuments.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
			cancellationToken,
			documentName,
			allowOpen: false);

	[McpServerTool(Name = "inventor_session", Title = "Read the Inventor session", ReadOnly = true, OpenWorld = false)]
	[Description("""
		Reports whether an Inventor session is reachable, which version it is, and which document is active. Call this
		first when you are unsure what Inventor is doing. If a modal dialog blocks Inventor, it returns blocked-by-dialog
		at once, with the dialog, and sends nothing to Inventor.

		It also gives the active project (.ipj), its workspace and library paths, whether iLogic rules are on, and for
		each open document (up to 200) whether it is modifiable. A write to a document that is not modifiable, ex. one
		in a library path or checked in to Vault, fails with only E_FAIL.

		release says how this session picked its Inventor release (selection: chosen, environment or automatic), which
		release it chose, and which releases run now. Change the release with inventor_use_release.
		startedHere lists the processes that this session started: the user or another session opened each other one.
		previous lists the hidden ones that this session left and that are still open. No user can see them, so tell the
		user. To close one, choose it with inventor_use_release and keepPrevious true, call inventor_stop, and go back.

		To wait for an Inventor that is still starting, set waitSeconds: the server polls the bridge for you, and never
		starts Inventor. The wait stops early with blocked-by-dialog when a dialog holds the start, ex. a Vault sign-in:
		tell the user, and never answer it for them. Do not write your own wait loop in a shell (ex. a loop that lists
		named pipes or Inventor processes). Git Bash cannot list named pipes, and a pipe name alone does not prove that
		Inventor is ready.
		""")]
	public static async Task<object> SessionAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		StartedInventors started,
		HiddenInventorJobs jobs,
		IProgress<ProgressNotificationValue> progress,
		[Description("Seconds to wait for the bridge to answer before the result, 0 to 45. Default 0. Use it after inventor_start returns still-starting, or while the user starts Inventor. Call again to wait longer.")] int waitSeconds = 0,
		CancellationToken cancellationToken = default)
	{
		await WaitForAnswerAsync(bridge, TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0, (int)_startWaitLimit.TotalSeconds)), progress, cancellationToken).ConfigureAwait(false);

		return await UnlessBlockedAsync(
			bridge,
			() => SafeAsync(async () =>
			{
				Contracts.Models.SessionInfo session = await bridge.InvokeAsync<Contracts.Models.SessionInfo>(BridgeOperations.Session, null, cancellationToken).ConfigureAwait(false);

				// A hidden start that took longer than its wait was not shielded then.
				if (await ShieldHiddenAsync(bridge, selection, started, jobs, cancellationToken).ConfigureAwait(false) is { } taken)
					return taken;

				JsonElement state = await ReadSessionStateAsync(bridge, documentName: null, cancellationToken).ConfigureAwait(false);

				return (object)new
				{
					session,
					release = new { selection = selection.Source, chosen = selection.Chosen, chosenProcessId = selection.ChosenProcessId, running = selection.RunningReleases(), instances = Instances(selection), startedHere = started.Running(), previous = bridge.InventorProcessId is int inUse ? PreviousInventors(selection, started, inUse).Select(static instance => instance.ProcessId) : [] },
					state
				};
			}),
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 	Polls the bridge until it answers, until a dialog holds the start, or until the wait ends.
	/// </summary>
	/// <remarks>
	/// 	Returns quietly in each case. The call after it reports why the bridge cannot be reached, or the dialog.
	/// 	A dialog at the start needs a person, so a longer wait cannot help.
	/// 	Never runs longer than the wait, so a client's limit for one call allows for the wait alone.
	/// </remarks>
	internal static async Task WaitForAnswerAsync(BridgeClient bridge, TimeSpan wait, IProgress<ProgressNotificationValue> progress, CancellationToken cancellationToken)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		TimeSpan left;

		while ((left = wait - stopwatch.Elapsed) > TimeSpan.Zero)
		{
			progress.Report(new ProgressNotificationValue
			{
				Progress = (float)stopwatch.Elapsed.TotalSeconds,
				Total = (float)wait.TotalSeconds,
				Message = "Waiting for Inventor to load the MCP bridge add-in."
			});

			// An attempt on a busy pipe waits for the bridge's connect timeout, so it gets only the time that is left.
			using CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			attempt.CancelAfter(left);

			try
			{
				if (await bridge.TryConnectAsync(attempt.Token).ConfigureAwait(false))
					return;
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested is false)
			{
				return;
			}
			catch (InventorBridgeException)
			{
				// Another release, or a host that is not this user's Inventor. Waiting cannot change that.
				return;
			}

			if (await bridge.GetStartingBlockStateAsync(cancellationToken).ConfigureAwait(false) is { Blocked: true, Dialogs.Count: > 0 })
				return;

			left = wait - stopwatch.Elapsed;

			if (left <= TimeSpan.Zero)
				return;

			await Task.Delay(left < _startPollInterval ? left : _startPollInterval, cancellationToken).ConfigureAwait(false);
		}
	}

	[McpServerTool(Name = "inventor_documents", Title = "List open documents", ReadOnly = true, OpenWorld = false)]
	[Description("Lists every document open in the Inventor session, with its full path, type, unsaved state, and whether it needs a rebuild.")]
	public static Task<object> DocumentsAsync(BridgeClient bridge, CancellationToken cancellationToken) =>
		SafeAsync(() => bridge.InvokeAsync<IReadOnlyList<Contracts.Models.DocumentInfo>>(BridgeOperations.Documents, null, cancellationToken));

	[McpServerTool(Name = "inventor_assembly_tree", Title = "Read the assembly tree", ReadOnly = true, OpenWorld = false)]
	[Description("Walks the occurrence tree of an open assembly, reporting suppression, visibility, grounding, and the file each occurrence references. Large assemblies are truncated rather than refused. Use summary for a large assembly: it gives the count at each depth and the unique documents. A tree over the output limit is returned as the summary, with a message.")]
	public static Task<object> AssemblyTreeAsync(
		BridgeClient bridge,
		[Description("A display name, a full path, or a full document name (the path with the model state) of the open assembly. Omit for the active document: during an edit in place, that is the document in edit.")] string? documentName = null,
		[Description("Deepest level to walk. Default 4.")] int maxDepth = 4,
		[Description("Maximum occurrences to return. Default 2000.")] int maxNodes = 2000,
		[Description("Return the counts at each depth and the unique documents, not the tree. Default false.")] bool summary = false,
		CancellationToken cancellationToken = default) =>
		SafeAsync(async () => ShapeTree(
			await bridge.InvokeAsync<Contracts.Models.AssemblyTree>(
				BridgeOperations.AssemblyTree,
				new AssemblyTreeRequest(documentName, maxDepth <= 0 ? 4 : maxDepth, maxNodes <= 0 ? 2000 : maxNodes),
				cancellationToken).ConfigureAwait(false),
			summary));

	/// <summary>
	/// 	The most characters of tree that a result holds before it becomes a summary.
	/// </summary>
	/// <remarks>
	/// 	One tree at depth 3 gave 106,000 characters, over a client's limit for one result.
	/// </remarks>
	private const int MaxTreeCharacters = OutputLimit.MaxCharacters;

	private const int MaxSummaryDocuments = 200;

	internal static object ShapeTree(Contracts.Models.AssemblyTree tree, bool summary)
	{
		if (summary)
			return SummarizeTree(tree, message: null);

		int characters = JsonSerializer.Serialize(tree, BridgeProtocol.SerializerOptions).Length;

		return characters <= MaxTreeCharacters
			? tree
			: SummarizeTree(
				tree,
				$"The tree is {characters:N0} characters, over the limit of {MaxTreeCharacters:N0}, so this is the summary. " +
				"Call again with a smaller maxDepth or maxNodes for the tree.");
	}

	private static object SummarizeTree(Contracts.Models.AssemblyTree tree, string? message)
	{
		List<(Contracts.Models.OccurrenceNode Node, int Depth)> nodes = [];
		Stack<(Contracts.Models.OccurrenceNode Node, int Depth)> pending = new(tree.Roots.Reverse().Select(static root => (root, 1)));

		while (pending.TryPop(out (Contracts.Models.OccurrenceNode Node, int Depth) entry))
		{
			nodes.Add(entry);

			foreach (Contracts.Models.OccurrenceNode child in entry.Node.Children.Reverse())
				pending.Push((child, entry.Depth + 1));
		}

		List<object> documents = [.. nodes
			.GroupBy(static entry => entry.Node.ReferencedFile, StringComparer.OrdinalIgnoreCase)
			.OrderByDescending(static group => group.Count())
			.Take(MaxSummaryDocuments)
			.Select(static group => new
			{
				file = group.Key,
				documentType = group.First().Node.DocumentType,
				occurrences = group.Count(),
				suppressed = group.Count(static entry => entry.Node.IsSuppressed)
			})];

		return new
		{
			message,
			document = tree.Document,
			totalNodes = tree.TotalNodes,
			truncated = tree.Truncated,
			countByDepth = nodes.GroupBy(static entry => entry.Depth).OrderBy(static group => group.Key).Select(static group => new { depth = group.Key, occurrences = group.Count() }),
			suppressedOccurrences = nodes.Count(static entry => entry.Node.IsSuppressed),
			uniqueDocuments = nodes.Select(static entry => entry.Node.ReferencedFile).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
			documents,
			documentsLeftOut = Math.Max(0, nodes.Select(static entry => entry.Node.ReferencedFile).Distinct(StringComparer.OrdinalIgnoreCase).Count() - MaxSummaryDocuments)
		};
	}

	[McpServerTool(Name = "inventor_activity", Title = "Read the activity feed", ReadOnly = true, OpenWorld = false)]
	[Description("Reads the feed of Inventor events recorded since a cursor: documents opened or saved, and every committed transaction with the command name behind it. Use this to see what an automation loop actually did, in order. Pass the nextSequence from the previous call. Reading removes nothing, so other clients see the same events.")]
	public static Task<object> ActivityAsync(
		BridgeClient bridge,
		[Description("Return events after this sequence number. Pass 0 for everything still buffered.")] long sinceSequence = 0,
		[Description("Maximum events to return. Default 200.")] int maxEntries = 200,
		CancellationToken cancellationToken = default) =>
		SafeAsync(() => bridge.InvokeAsync<Contracts.Models.ActivityFeed>(
			BridgeOperations.Activity,
			new ActivityRequest(sinceSequence < 0 ? 0 : sinceSequence, maxEntries <= 0 ? 200 : maxEntries),
			cancellationToken));
}
