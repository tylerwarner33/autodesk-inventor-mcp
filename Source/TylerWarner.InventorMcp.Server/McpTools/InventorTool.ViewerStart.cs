using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <remarks>
/// 	The Inventor that the viewer starts for one export, when no Inventor has the model and the user clicks the button.
/// 	It is not in <see cref="StartedInventors"/>: no tool and no model uses it, and it closes after the export.
/// 	See <c>Docs/Architecture.md</c>, "The viewer starts its own Inventor".
/// </remarks>
internal static partial class InventorTool
{
	/// <summary>
	/// 	The error code of an Inventor that the viewer started and that did not export.
	/// </summary>
	private const string ViewerInventorFailed = "viewer-inventor-failed";

	/// <summary>
	/// 	How long the viewer waits for its Inventor to host the bridge.
	/// </summary>
	private static readonly TimeSpan _viewerStartLimit = TimeSpan.FromSeconds(90);

	/// <summary>
	/// 	How long the viewer waits for its Inventor to quit before it ends the process.
	/// </summary>
	private static readonly TimeSpan _viewerQuitLimit = TimeSpan.FromSeconds(15);

	/// <summary>
	/// 	Finds the release that opens a model for the viewer.
	/// </summary>
	/// <param name="installations">
	/// 	The installed releases.
	/// </param>
	/// <param name="documentName">
	/// 	The full document name from <c>inventor_view</c>.
	/// </param>
	/// <param name="releaseYear">
	/// 	The release that had the model open, or null. An older one cannot open the file.
	/// </param>
	/// <returns>
	/// 	The release.
	/// </returns>
	/// <exception cref="InventorBridgeException">
	/// 	A new Inventor cannot open the model.
	/// </exception>
	internal static InventorRelease ReleaseForViewer(InventorInstallations installations, string documentName, int? releaseYear)
	{
		if (Path.IsPathFullyQualified(documentName) is false || File.Exists(documentName) is false)
		{
			throw new InventorBridgeException(
				ViewerInventorFailed,
				"A new Inventor cannot open this model, because it is not a saved file, or it is a model state of one. Open it in Inventor, and ask Claude to show it again.");
		}

		return installations.FindInstalled().FirstOrDefault(release => release.Year == releaseYear && release.AddInDeployed)
			?? throw new InventorBridgeException(
				ViewerInventorFailed,
				$"Inventor {releaseYear} with the MCP bridge add-in is not installed, so the viewer cannot start it. Ask Claude to show the model again.");
	}

	/// <summary>
	/// 	The document of the panel when no Inventor runs. The panel then offers to start one.
	/// </summary>
	/// <param name="selection">
	/// 	The release that the session chose, and the releases that the environment lists.
	/// </param>
	/// <param name="installations">
	/// 	The installed releases.
	/// </param>
	/// <param name="documentName">
	/// 	The document that the model named.
	/// </param>
	/// <returns>
	/// 	The facts and the release that opens the file, or null when only a running Inventor can show the document: it is
	/// 	not the full path of a saved part or assembly, or no release with the add-in can open it.
	/// </returns>
	internal static (JsonElement Facts, int ReleaseYear)? FactsOfClosedModel(ReleaseSelection selection, InventorInstallations installations, string? documentName)
	{
		if (documentName is null || Path.IsPathFullyQualified(documentName) is false || File.Exists(documentName) is false)
			return null;

		string? type = Path.GetExtension(documentName).ToUpperInvariant() switch
		{
			".IPT" => "part",
			".IAM" => "assembly",
			_ => null
		};

		if (type is null || ReleaseForClosedModel(selection, installations, InventorFileRelease.Read(documentName)) is not int releaseYear)
			return null;

		JsonElement facts = JsonSerializer.SerializeToElement(new
		{
			document = Path.GetFileName(documentName),
			documentName,
			type,
			startsInventor = ViewerExports.FindUnchanged(documentName) is null
		});

		return (facts, releaseYear);
	}

	/// <summary>
	/// 	Chooses the release for a file: the one of the session, or else the default one of Windows, or else the oldest one.
	/// 	It must be able to open the file. When the release of the file is not known, the newest one can open it.
	/// </summary>
	/// <remarks>
	/// 	Each start makes its release the default for Inventor files and for COM, also a hidden start. So the default one
	/// 	comes first, and the view of an old file does not change it. See <c>.agents/rules/hidden-inventor.md</c>.
	/// </remarks>
	private static int? ReleaseForClosedModel(ReleaseSelection selection, InventorInstallations installations, int? savedYear)
	{
		List<int> years =
		[
			.. installations.FindInstalled()
				.Where(release => release.AddInDeployed && (savedYear is null || release.Year >= savedYear))
				.Select(static release => release.Year)
				.Order()
		];

		if (selection.Chosen is int chosen)
			return years.Contains(chosen) ? chosen : null;

		if (selection.EnvironmentReleases is { } listed)
			years = [.. years.Where(listed.Contains)];

		if (years.Count == 0)
			return null;

		if (savedYear is null)
			return years[^1];

		return installations.DefaultYear() is int defaultYear && years.Contains(defaultYear) ? defaultYear : years[0];
	}

	/// <summary>
	/// 	Starts a hidden Inventor, runs a snippet on a file in it, and closes it.
	/// </summary>
	/// <param name="viewerBridge">
	/// 	The connection of the viewer.
	/// </param>
	/// <param name="release">
	/// 	The release to start.
	/// </param>
	/// <param name="snippet">
	/// 	The snippet. It opens the file, changes nothing, and closes the file with no save.
	/// </param>
	/// <param name="documentName">
	/// 	The path of the file.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the call. The Inventor closes also then.
	/// </param>
	/// <returns>
	/// 	The JSON result of the snippet.
	/// </returns>
	private static Task<JsonElement> RunInViewerInventorAsync(ViewerBridge viewerBridge, InventorRelease release, string snippet, string documentName, CancellationToken cancellationToken) =>
		viewerBridge.RunExclusiveAsync(
			async client =>
			{
				using Process inventor = await StartViewerInventorAsync(release, cancellationToken).ConfigureAwait(false);
				bool isOurs = true;

				try
				{
					_ = InventorLauncher.DisablePowerThrottling(inventor);
					_ = viewerBridge.Jobs.Add(inventor);
					viewerBridge.Choose(release.Year, inventor.Id);
					await WaitForViewerInventorAsync(client, release, inventor, cancellationToken).ConfigureAwait(false);

					if (IsTaken(await RunJsonSnippetAsync(client, ShieldSnippet, cancellationToken).ConfigureAwait(false)))
					{
						// The other program works in it, so it must not end here.
						isOurs = false;
						_ = viewerBridge.Jobs.SetEndWithServer(inventor.Id, endWithServer: false);

						throw new InventorBridgeException(ViewerInventorFailed, "Another program took the Inventor that the viewer started. Click the button again.");
					}

					return await RunJsonSnippetAsync(client, snippet, cancellationToken, documentName).ConfigureAwait(false);
				}
				catch (InventorBridgeException exception) when (exception.Code == BridgeErrorCodes.BlockedByDialog)
				{
					// The dialog closes with the Inventor, so the user cannot answer it.
					throw new InventorBridgeException(ViewerInventorFailed, $"A dialog stopped the Inventor that the viewer started. Open the model in Inventor yourself, and ask Claude to show it again. {exception.Message}");
				}
				finally
				{
					if (isOurs)
						await CloseViewerInventorAsync(client, inventor).ConfigureAwait(false);
				}
			},
			cancellationToken);

	private static async Task<Process> StartViewerInventorAsync(InventorRelease release, CancellationToken cancellationToken)
	{
		// InventorLauncher.StartHidden permits one start at a time.
		await _startGate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			return InventorLauncher.StartHidden(release.ExecutablePath);
		}
		catch (Win32Exception exception)
		{
			throw new InventorBridgeException(ViewerInventorFailed, $"{release.DisplayName} could not be started. {exception.Message}");
		}
		finally
		{
			_ = _startGate.Release();
		}
	}

	private static async Task WaitForViewerInventorAsync(BridgeClient client, InventorRelease release, Process inventor, CancellationToken cancellationToken)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();

		while (await client.TryConnectAsync(cancellationToken).ConfigureAwait(false) is false)
		{
			if (inventor.HasExited)
				throw new InventorBridgeException(ViewerInventorFailed, $"{release.DisplayName} started and then ended before it could export the model.");

			if (await client.GetStartingBlockStateAsync(cancellationToken).ConfigureAwait(false) is { Blocked: true, Dialogs.Count: > 0 } blocked)
				throw new InventorBridgeException(BridgeErrorCodes.BlockedByDialog, blocked.Summary ?? "Inventor waits at a dialog.");

			if (stopwatch.Elapsed >= _viewerStartLimit)
				throw new InventorBridgeException(ViewerInventorFailed, $"{release.DisplayName} did not finish its start within {_viewerStartLimit.TotalSeconds:0} s.");

			await Task.Delay(_startPollInterval, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>
	/// 	Quits the Inventor of the viewer, and ends the process when it does not quit.
	/// </summary>
	/// <remarks>
	/// 	The end by force is safe here: only the export ran in this Inventor, so it holds no work.
	/// 	It runs also after a cancel, so it has its own limit.
	/// </remarks>
	private static async Task CloseViewerInventorAsync(BridgeClient client, Process inventor)
	{
		using CancellationTokenSource limit = new(_viewerQuitLimit);

		try
		{
			await QuitAsync(client, limit.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// Inventor does not answer. The wait below ends the process.
		}

		if (await WaitForExitAsync(inventor, _viewerQuitLimit, CancellationToken.None).ConfigureAwait(false))
			return;

		try
		{
			inventor.Kill();
		}
		catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
		{
			// The process ended meanwhile. If not, its job ends it with the server.
		}
	}
}
