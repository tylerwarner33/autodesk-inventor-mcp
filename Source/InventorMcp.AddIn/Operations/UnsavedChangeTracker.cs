using System.Runtime.InteropServices;

using Inventor;

using InventorMcp.AddIn.Bridge;

namespace InventorMcp.AddIn.Operations;

/// <summary>
/// 	Fills an <see cref="UnsavedChangeLedger"/> from Inventor's events, so the guard for unsaved changes knows if a
/// 	person changed a document since the last save.
/// </summary>
/// <remarks>
/// 	A bridge call runs as work of <see cref="MainThreadDispatcher"/> on Inventor's main thread. While it runs, Inventor
/// 	takes no input from a person, so a change event at that time comes from the call. A change event at another time
/// 	comes from a person or another program. A save or a close forgets the changes of the document.
/// </remarks>
/// <param name="inventor">
/// 	The running Inventor application.
/// </param>
/// <param name="mainThread">
/// 	The dispatcher that runs the bridge calls.
/// </param>
internal sealed class UnsavedChangeTracker(Application inventor, MainThreadDispatcher mainThread) : IDisposable
{
	private readonly Application _inventor = inventor;
	private readonly MainThreadDispatcher _mainThread = mainThread;
	private readonly UnsavedChangeLedger _ledger = new();

	// These hold the connection points open. A local would be collected and the sinks would silently disconnect.
	private ApplicationEvents? _applicationEvents;
	private TransactionEvents? _transactionEvents;

	private bool _disposed;

	/// <summary>
	/// 	Subscribes to the Inventor events. Must be called from Inventor's main thread.
	/// </summary>
	public void Start()
	{
		_applicationEvents = _inventor.ApplicationEvents;
		_transactionEvents = _inventor.TransactionManager.TransactionEvents;

		_applicationEvents.OnDocumentChange += OnDocumentChange;
		_applicationEvents.OnNewDocument += OnNewDocument;
		_applicationEvents.OnOpenDocument += OnOpenDocument;
		_applicationEvents.OnSaveDocument += OnSaveDocument;
		_applicationEvents.OnCloseDocument += OnCloseDocument;

		_transactionEvents.OnUndo += OnUndoOrRedo;
		_transactionEvents.OnRedo += OnUndoOrRedo;
	}

	/// <summary>
	/// 	Says if a call must have <c>allowUnsavedChanges</c> to change a document. Must be called from Inventor's main
	/// 	thread.
	/// </summary>
	/// <param name="document">
	/// 	The document.
	/// </param>
	/// <returns>
	/// 	True when the document has unsaved changes that did not all come from bridge calls.
	/// </returns>
	public bool NeedsConsent(Document document) => _ledger.NeedsConsent(KeyOf(document), document.Dirty);

	private static string KeyOf(_Document document) => UnsavedChangeLedger.KeyOf(document.FullFileName, document.DisplayName);

	private static string KeyOf(Document document) => UnsavedChangeLedger.KeyOf(document.FullFileName, document.DisplayName);

	private void Changed(_Document? document)
	{
		if (document is null)
			return;

		try
		{
			bool inBridgeCall = _mainThread.IsRunningWork;
			_ledger.Changed(KeyOf(document), inBridgeCall);

			if (inBridgeCall)
				return;

			// A person who edits a part in place in an assembly changes the part too. Each referenced document with
			// unsaved changes is marked, so the guard stays on for it.
			foreach (Document referenced in document.AllReferencedDocuments)
			{
				if (referenced.Dirty)
					_ledger.Changed(KeyOf(referenced), inBridgeCall: false);
			}
		}
		catch (Exception exception)
		{
			// A document being torn down can refuse the call. A missing record keeps the guard on.
			BridgeLog.Write($"Could not record a change of a document. {exception.Message}");
		}
	}

	private void Forget(_Document? document)
	{
		if (document is null)
			return;

		try
		{
			_ledger.Forget(KeyOf(document));
		}
		catch (Exception exception)
		{
			BridgeLog.Write($"Could not forget the changes of a document. {exception.Message}");
		}
	}

	private void OnDocumentChange(_Document documentObject, EventTimingEnum beforeOrAfter, CommandTypesEnum reasonsForChange, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		if (beforeOrAfter is EventTimingEnum.kAfter)
			Changed(documentObject);
	}

	private void OnNewDocument(_Document documentObject, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		// A document that a bridge call made or opened holds no work of a person, also when the open marks it changed
		// (ex. a migration, or the update of a generated drawing).
		if (beforeOrAfter is EventTimingEnum.kAfter && _mainThread.IsRunningWork)
			Changed(documentObject);
	}

	private void OnOpenDocument(_Document documentObject, string fullDocumentName, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		if (beforeOrAfter is EventTimingEnum.kAfter && _mainThread.IsRunningWork)
			Changed(documentObject);
	}

	private void OnSaveDocument(_Document documentObject, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		// Before and after: a first save, or a save as, changes the key of the document.
		if (beforeOrAfter is EventTimingEnum.kBefore or EventTimingEnum.kAfter)
			Forget(documentObject);
	}

	private void OnCloseDocument(_Document documentObject, string fullDocumentName, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		// Before the close, because the document cannot be read afterwards.
		if (beforeOrAfter is EventTimingEnum.kBefore)
			Forget(documentObject);
	}

	private void OnUndoOrRedo(Transaction transactionObject, NameValueMap context, EventTimingEnum beforeOrAfter, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		if (beforeOrAfter is EventTimingEnum.kAfter)
			Changed(transactionObject.Document);
	}

	public void Dispose()
	{
		if (_disposed)
			return;

		_disposed = true;

		try
		{
			if (_applicationEvents is not null)
			{
				_applicationEvents.OnDocumentChange -= OnDocumentChange;
				_applicationEvents.OnNewDocument -= OnNewDocument;
				_applicationEvents.OnOpenDocument -= OnOpenDocument;
				_applicationEvents.OnSaveDocument -= OnSaveDocument;
				_applicationEvents.OnCloseDocument -= OnCloseDocument;
			}

			if (_transactionEvents is not null)
			{
				_transactionEvents.OnUndo -= OnUndoOrRedo;
				_transactionEvents.OnRedo -= OnUndoOrRedo;
			}
		}
		catch (Exception exception)
		{
			// Inventor can be shutting down, and its event sources can be gone.
			BridgeLog.Write($"Could not unsubscribe the unsaved change events. {exception.Message}");
		}

		// Release the wrappers that hold the connection points open, so they do not keep Inventor alive after it closes.
		ReleaseComObject(_transactionEvents);
		ReleaseComObject(_applicationEvents);

		_applicationEvents = null;
		_transactionEvents = null;
	}

	private static void ReleaseComObject(object? comObject)
	{
		if (comObject is null || Marshal.IsComObject(comObject) is false)
			return;

		try
		{
			_ = Marshal.ReleaseComObject(comObject);
		}
		catch (Exception exception)
		{
			BridgeLog.Write($"Could not release a COM object during shutdown. {exception.Message}");
		}
	}
}
