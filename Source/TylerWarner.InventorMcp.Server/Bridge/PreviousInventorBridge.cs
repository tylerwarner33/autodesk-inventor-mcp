namespace TylerWarner.InventorMcp.Server.Bridge;

/// <summary>
/// 	The connection that closes a hidden Inventor which this session no longer uses.
/// </summary>
/// <remarks>
/// 	It has its own selection. With the selection of the session, a parallel call of the model could reach the Inventor
/// 	that closes.
/// </remarks>
/// <param name="client">
/// 	The connection, which uses <paramref name="selection"/>. This object disposes it.
/// </param>
/// <param name="selection">
/// 	The selection of this connection. No other tool uses it.
/// </param>
internal sealed class PreviousInventorBridge(BridgeClient client, ReleaseSelection selection) : IAsyncDisposable
{
	/// <summary>
	/// 	Lets one call run at a time, because a change of the process closes the connection.
	/// </summary>
	private readonly SemaphoreSlim _gate = new(1, 1);

	/// <summary>
	/// 	Runs a call in one Inventor process, and closes the connection after it.
	/// </summary>
	/// <param name="inventor">
	/// 	The process.
	/// </param>
	/// <param name="call">
	/// 	The call. It gets the connection to use.
	/// </param>
	/// <param name="cancellationToken">
	/// 	Cancels the wait for an earlier call.
	/// </param>
	/// <typeparam name="TResult">
	/// 	The type of the result.
	/// </typeparam>
	/// <returns>
	/// 	The result of the call.
	/// </returns>
	public async Task<TResult> RunAsync<TResult>(PipeInstance inventor, Func<BridgeClient, Task<TResult>> call, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			selection.ChooseProcess(inventor.ReleaseYear, inventor.ProcessId);

			return await call(client).ConfigureAwait(false);
		}
		finally
		{
			await client.CloseAsync().ConfigureAwait(false);
			_ = _gate.Release();
		}
	}

	public async ValueTask DisposeAsync()
	{
		await client.DisposeAsync().ConfigureAwait(false);
		_gate.Dispose();
	}
}
