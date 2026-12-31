using System.Collections.Concurrent;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Bridge;

/// <summary>
/// 	The connection of the viewer panel to the Inventor process that holds the model of the panel.
/// </summary>
/// <remarks>
/// 	Claude Desktop sends the calls of a panel to a second server process, which does not know the Inventor that the
/// 	model chose. So the panel names the process, from the result of <c>inventor_view</c>.
/// 	The viewer has its own selection and connection. With the shared ones, a click in an old panel would move the later
/// 	calls of the model, writes included, to a different Inventor in a client that starts the server one time.
/// 	See <c>.agents/rules/mcp-clients.md</c>, "Panels in Claude Desktop chat".
/// </remarks>
/// <param name="shared">
/// 	The connection of the other tools, for a panel whose process is not known or hosts no bridge.
/// </param>
/// <param name="client">
/// 	The connection of the viewer, which uses <paramref name="selection"/>. This object disposes it.
/// </param>
/// <param name="selection">
/// 	The selection of the viewer. No other tool uses it.
/// </param>
/// <param name="jobs">
/// 	Ends an Inventor that the viewer started with this object. Not the jobs of the other tools, because the cleanup of
/// 	the server turns those off for an Inventor that can hold work of the user. This object disposes it.
/// </param>
internal sealed class ViewerBridge(BridgeClient shared, BridgeClient client, ReleaseSelection selection, HiddenInventorJobs jobs) : IAsyncDisposable
{
	/// <summary>
	/// 	Lets one panel call run at a time, because a change of the process closes the connection.
	/// </summary>
	private readonly SemaphoreSlim _gate = new(1, 1);

	private readonly ConcurrentDictionary<string, bool> _loaded = new(StringComparer.Ordinal);

	/// <summary>
	/// 	Runs a call in the Inventor process of the panel.
	/// </summary>
	/// <param name="processId">
	/// 	The process from the result of <c>inventor_view</c>, or null for a panel from before this value existed.
	/// </param>
	/// <param name="documentName">
	/// 	The full document name of the model.
	/// </param>
	/// <param name="call">
	/// 	The call. It gets the connection to use.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the wait for an earlier panel call.
	/// </param>
	/// <typeparam name="TResult">
	/// 	The type of the result.
	/// </typeparam>
	/// <returns>
	/// 	The result of the call.
	/// </returns>
	/// <exception cref="InventorBridgeException">
	/// 	No Inventor that can open the model runs.
	/// </exception>
	public async Task<TResult> RunAsync<TResult>(int? processId, string documentName, Func<BridgeClient, Task<TResult>> call, CancellationToken cancellationToken)
	{
		// The user can restart Inventor while the panel stays in the chat. The export only reads, and it names the document
		// in full, so it can then go to the Inventor that the other tools use.
		if (processId is not int process || selection.RunningInstances().FirstOrDefault(instance => instance.ProcessId == process) is not { } inventor)
		{
			await RequireReleaseThatOpensAsync(documentName, cancellationToken).ConfigureAwait(false);

			return await call(shared).ConfigureAwait(false);
		}

		return await RunExclusiveAsync(
			viewer =>
			{
				Choose(inventor.ReleaseYear, inventor.ProcessId);

				return call(viewer);
			},
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// 	Refuses the Inventor of the other tools when it is older than the release that saved the model.
	/// </summary>
	/// <remarks>
	/// 	It cannot open the file, so for this model no Inventor runs. With that code, the panel offers to start one.
	/// 	When the release of the file is not known, the call runs and Inventor decides.
	/// </remarks>
	private async Task RequireReleaseThatOpensAsync(string documentName, CancellationToken cancellationToken)
	{
		if (Path.IsPathFullyQualified(documentName) is false || InventorFileRelease.Read(documentName) is not int savedYear)
			return;

		await shared.RequireConnectionAsync(cancellationToken).ConfigureAwait(false);

		if (shared.ReleaseYear is int runningYear && runningYear < savedYear)
		{
			throw new InventorBridgeException(
				BridgeErrorCodes.NotRunning,
				$"Inventor {runningYear} runs, but it cannot open this model, because Inventor {savedYear} saved it.");
		}
	}

	/// <summary>
	/// 	Records that the user loaded the model of a panel.
	/// </summary>
	/// <remarks>
	/// 	A host builds the panel again when the user comes back to the chat, and the new page knows nothing of the click.
	/// 	See <c>.agents/rules/mcp-clients.md</c>.
	/// </remarks>
	/// <param name="viewId">
	/// 	The id that the result of <c>inventor_view</c> gave the panel.
	/// </param>
	public void RememberLoaded(string viewId) => _ = _loaded.TryAdd(viewId, true);

	/// <summary>
	/// 	Tells if <see cref="RememberLoaded"/> recorded the panel in this server process.
	/// </summary>
	/// <param name="viewId">
	/// 	The id of the panel.
	/// </param>
	/// <returns>
	/// 	True when it did.
	/// </returns>
	public bool WasLoaded(string viewId) => _loaded.ContainsKey(viewId);

	/// <summary>
	/// 	The jobs of the Inventors that the viewer starts.
	/// </summary>
	public HiddenInventorJobs Jobs { get; } = jobs;

	/// <summary>
	/// 	Sets the Inventor process of the viewer. Call it only in <see cref="RunExclusiveAsync"/>.
	/// </summary>
	/// <param name="releaseYear">
	/// 	The release of the process.
	/// </param>
	/// <param name="processId">
	/// 	The id of the process.
	/// </param>
	public void Choose(int releaseYear, int processId) => selection.ChooseProcess(releaseYear, processId);

	/// <summary>
	/// 	Runs a call on the connection of the viewer, with no other panel call at the same time.
	/// </summary>
	/// <param name="call">
	/// 	The call. It chooses the process, and gets the connection.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the wait for an earlier panel call.
	/// </param>
	/// <typeparam name="TResult">
	/// 	The type of the result.
	/// </typeparam>
	/// <returns>
	/// 	The result of the call.
	/// </returns>
	public async Task<TResult> RunExclusiveAsync<TResult>(Func<BridgeClient, Task<TResult>> call, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			client.ClientName = shared.ClientName;

			return await call(client).ConfigureAwait(false);
		}
		finally
		{
			_ = _gate.Release();
		}
	}

	public async ValueTask DisposeAsync()
	{
		await client.DisposeAsync().ConfigureAwait(false);
		Jobs.Dispose();
		_gate.Dispose();
	}
}
