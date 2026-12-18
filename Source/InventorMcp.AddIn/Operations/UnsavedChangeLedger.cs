namespace InventorMcp.AddIn.Operations;

/// <summary>
/// 	Records who made the unsaved changes of each document: a bridge call (a tool), or someone else (a person in
/// 	Inventor, or another program).
/// </summary>
/// <remarks>
/// 	The guard for unsaved changes uses it: a call may change a document whose unsaved changes all came from bridge
/// 	calls, because no person's work is at risk. A change from outside a bridge call, or a document that has unsaved
/// 	changes with no record, keeps the guard on. Use it only from Inventor's main thread. It has no Inventor types, so the
/// 	unit tests compile it. See <c>Docs/Architecture.md</c>, "The guard for unsaved changes".
/// </remarks>
internal sealed class UnsavedChangeLedger
{
	private readonly Dictionary<string, Origin> _documents = new(StringComparer.OrdinalIgnoreCase);

	[Flags]
	private enum Origin
	{
		None = 0,
		Bridge = 1,
		Outside = 2
	}

	/// <summary>
	/// 	Records a change of a document.
	/// </summary>
	/// <param name="document">
	/// 	The key of the document (see <see cref="KeyOf"/>).
	/// </param>
	/// <param name="inBridgeCall">
	/// 	True when a bridge call made the change.
	/// </param>
	public void Changed(string document, bool inBridgeCall) =>
		_documents[document] = OriginOf(document) | (inBridgeCall ? Origin.Bridge : Origin.Outside);

	/// <summary>
	/// 	Forgets the changes of a document that was saved or closed. The saved file holds them now, or they are gone.
	/// </summary>
	/// <param name="document">
	/// 	The key of the document.
	/// </param>
	public void Forget(string document) => _documents.Remove(document);

	/// <summary>
	/// 	Says if a call must have <c>allowUnsavedChanges</c> to change a document.
	/// </summary>
	/// <param name="document">
	/// 	The key of the document.
	/// </param>
	/// <param name="dirty">
	/// 	True when the document has unsaved changes.
	/// </param>
	/// <returns>
	/// 	True when the document has unsaved changes that did not all come from bridge calls.
	/// </returns>
	public bool NeedsConsent(string document, bool dirty) => dirty && OriginOf(document) is not Origin.Bridge;

	/// <summary>
	/// 	The key of a document: its file, or its display name when it was never saved.
	/// </summary>
	/// <remarks>
	/// 	The model states of one file share a key, so a change in one of them guards all of them.
	/// </remarks>
	/// <param name="fullFileName">
	/// 	The path of the file. COM gives null for a document that was never saved.
	/// </param>
	/// <param name="displayName">
	/// 	The display name of the document.
	/// </param>
	/// <returns>
	/// 	The key.
	/// </returns>
	public static string KeyOf(string? fullFileName, string? displayName) =>
		string.IsNullOrEmpty(fullFileName) ? $"unsaved:{displayName}" : fullFileName;

	private Origin OriginOf(string document) => _documents.GetValueOrDefault(document);
}
