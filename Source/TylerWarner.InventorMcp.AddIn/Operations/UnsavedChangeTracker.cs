using System.Runtime.InteropServices;

using Inventor;

using TylerWarner.InventorMcp.AddIn.Bridge;

namespace TylerWarner.InventorMcp.AddIn.Operations;

/// <summary>
/// 	Fills an <see cref="UnsavedChangeLedger"/> from Inventor's events, so the guard for unsaved changes knows if a
/// 	person changed a document since the last save.
/// </summary>
/// <remarks>
/// 	A bridge call runs as work of <see cref="MainThreadDispatcher"/> on Inventor's main thread. While it runs, Inventor
/// 	takes no input from a person, so a change event at that time comes from the call. A change event at another time
/// 	comes from a person or another program. The exception is work that runs a message loop (ex. a dialog, a pick):
/// 	<see cref="PersonActivityProbe"/> finds a modal window or input after the call started, and the change counts as a
/// 	person's.
/// 	A change event has a before and an after. The tracker reads <c>Dirty</c> at the before event. A bridge change to a
/// 	document that was dirty already, with no record, counts as a person's: the record has a gap, and the guard stays on.
/// 	A completed save or close forgets the changes of the document. A canceled or failed one keeps them.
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

	// The state of a document before a change, by key. Read at the before event, used at the after event.
	private readonly Dictionary<string, bool> _dirtyBefore = new(StringComparer.OrdinalIgnoreCase);

	// The key of a document before a save (by internal name) or before a close (by file name). Used at the after event.
	private readonly Dictionary<string, string> _keyBeforeSave = [];
	private readonly Dictionary<string, string> _keyBeforeClose = new(StringComparer.OrdinalIgnoreCase);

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

	/// <summary>
	/// 	Says if the change that happens now comes from a bridge call.
	/// </summary>
	/// <remarks>
	/// 	It is true only while a work item runs and no person can have used Inventor since it started.
	/// 	See <see cref="PersonActivityProbe"/>.
	/// </remarks>
	private bool InBridgeCall()
	{
		if (_mainThread.IsRunningWork is false)
			return false;

		try
		{
			return PersonActivityProbe.MayBeActive((IntPtr)_inventor.MainFrameHWND, _mainThread.WorkStartedTick) is false;
		}
		catch (Exception exception)
		{
			// A failed check keeps the guard on.
			BridgeLog.Write($"Could not check for a person during a bridge call. {exception.Message}");

			return false;
		}
	}

	// A change event has a before and an after. The state before tells if the document held unsaved changes already.
	// A missing value counts as dirty, because that keeps the guard on.
	private void ReadDirtyBefore(_Document? document)
	{
		if (document is null)
			return;

		try
		{
			_dirtyBefore[KeyOf(document)] = document.Dirty;
		}
		catch (Exception exception)
		{
			BridgeLog.Write($"Could not read the state of a document before a change. {exception.Message}");
		}
	}

	private void Changed(_Document? document, bool wasDirtyWhenUnknown = true)
	{
		if (document is null)
			return;

		try
		{
			string key = KeyOf(document);
			bool wasDirty = _dirtyBefore.Remove(key, out bool before) ? before : wasDirtyWhenUnknown;
			bool inBridgeCall = InBridgeCall();

			_ledger.Changed(key, inBridgeCall, wasDirty);

			if (inBridgeCall)
				return;

			// A person who edits a part in place in an assembly changes the part too. Only an assembly or a drawing holds
			// references that change this way. Each referenced document with unsaved changes is marked, so the guard
			// stays on for it. The walk runs for each change, because a later change can reach another part.
			if (document.DocumentType is DocumentTypeEnum.kAssemblyDocumentObject or DocumentTypeEnum.kDrawingDocumentObject)
				MarkDirtyReferences(document);
		}
		catch (Exception exception)
		{
			// A document being torn down can refuse the call. A missing record keeps the guard on.
			BridgeLog.Write($"Could not record a change of a document. {exception.Message}");
		}
	}

	private void MarkDirtyReferences(_Document document)
	{
		foreach (Document referenced in document.AllReferencedDocuments)
		{
			if (referenced.Dirty)
				_ledger.Changed(KeyOf(referenced), inBridgeCall: false, wasDirty: true);
		}
	}

	private void Forget(string key)
	{
		try
		{
			_ledger.Forget(key);
		}
		catch (Exception exception)
		{
			BridgeLog.Write($"Could not forget the changes of a document. {exception.Message}");
		}
	}

	private void OnDocumentChange(_Document documentObject, EventTimingEnum beforeOrAfter, CommandTypesEnum reasonsForChange, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		if (beforeOrAfter is EventTimingEnum.kBefore)
			ReadDirtyBefore(documentObject);
		else if (beforeOrAfter is EventTimingEnum.kAfter)
			Changed(documentObject);
	}

	private void OnNewDocument(_Document documentObject, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		// A document that a bridge call made or opened holds no work of a person, also when the open marks it changed
		// (ex. a migration, or the update of a generated drawing).
		if (beforeOrAfter is EventTimingEnum.kAfter && InBridgeCall())
			Changed(documentObject, wasDirtyWhenUnknown: false);
	}

	private void OnOpenDocument(_Document documentObject, string fullDocumentName, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		if (beforeOrAfter is EventTimingEnum.kAfter && InBridgeCall())
			Changed(documentObject, wasDirtyWhenUnknown: false);
	}

	private void OnSaveDocument(_Document documentObject, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		try
		{
			// A first save, or a save as, changes the key of the document, so the key before is kept. Only a completed save
			// forgets. A save that another add-in cancels, or that fails, leaves the document dirty and keeps the record.
			if (beforeOrAfter is EventTimingEnum.kBefore)
			{
				_keyBeforeSave[documentObject.InternalName] = KeyOf(documentObject);
			}
			else if (beforeOrAfter is EventTimingEnum.kAfter)
			{
				bool hadKey = _keyBeforeSave.Remove(documentObject.InternalName, out string? keyBefore);

				if (documentObject.Dirty)
					return;

				if (hadKey)
					Forget(keyBefore!);

				Forget(KeyOf(documentObject));
			}
		}
		catch (Exception exception)
		{
			// No forget keeps the record, and the guard stays on.
			BridgeLog.Write($"Could not read a document around a save. {exception.Message}");
		}
	}

	private void OnCloseDocument(_Document documentObject, string fullDocumentName, EventTimingEnum beforeOrAfter, NameValueMap context, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		try
		{
			// The document cannot be read after the close, so the key is read before it and used after it. Only a
			// completed close forgets. A document that stays open and dirty with no record stays guarded.
			if (beforeOrAfter is EventTimingEnum.kBefore)
			{
				_keyBeforeClose[fullDocumentName] = KeyOf(documentObject);
			}
			else if (beforeOrAfter is EventTimingEnum.kAfter && _keyBeforeClose.Remove(fullDocumentName, out string? keyBefore))
			{
				Forget(keyBefore);
			}
		}
		catch (Exception exception)
		{
			BridgeLog.Write($"Could not read a document around a close. {exception.Message}");
		}
	}

	private void OnUndoOrRedo(Transaction transactionObject, NameValueMap context, EventTimingEnum beforeOrAfter, out HandlingCodeEnum handlingCode)
	{
		handlingCode = HandlingCodeEnum.kEventNotHandled;

		try
		{
			// The read can fail while Inventor tears the transaction down, and an exception must not reach Inventor.
			_Document? document = transactionObject.Document;

			if (beforeOrAfter is EventTimingEnum.kBefore)
				ReadDirtyBefore(document);
			else if (beforeOrAfter is EventTimingEnum.kAfter)
				Changed(document);
		}
		catch (Exception exception)
		{
			BridgeLog.Write($"Could not read the document of an undo or a redo. {exception.Message}");
		}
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
