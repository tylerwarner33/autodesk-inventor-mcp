---
name: Vault
description: Why no tool checks files in or out of Vault, what each Vault route in Inventor does, and the safeguards for a check out tool
triggers:
  - Editing InventorTool.Vault.cs, or adding a tool that checks a file in or out
  - Calling the Vault add-in from a snippet or from the server
  - A Vault dialog that the server does not find
globs:
  - "Source/TylerWarner.InventorMcp.Server/McpTools/InventorTool.Vault.cs"
---

Checked on Inventor 2025.4 and 2027.2 with the Vault add-in, on test vaults. Inventor 2026 was not checked. Use a
test vault for each check, never a production one.

## The decision

`inventor_vault_status` reads the status. **No tool checks a file in or out, and none undoes a check out.** No route
is supported by Autodesk, runs with no dialog, and works on each release:

- The ribbon commands always show a dialog, and do not tell if the user pressed OK or Cancel.
- The COM object of the add-in has no check in.
- The .NET class that checks in with no dialog on 2025 reports success and **drops the BOM** of the assembly.
- The .NET class that does it correctly is only in the 2027 add-in, and has no documentation. Autodesk's own MCP server
	for Inventor 2027 (`InvMcpStdio.exe`) lists `checkin` and `checkout`. Use that server, not a copy of its tools.

## If a check out tool is built

`IFileUtility.CheckOutFile` can do it on 2025 and 2027. The skills `file-tools` and `safe-template-edit` tell the model
to never check files in or out, so change both in the same pull request. The rule about check in stays.

- Show the user the files, the server and the vault, and wait for a yes. Vault can sign in by itself, so the connected
	vault can be one that the user did not choose.
- Never sign in. With `kStatusNotLoggedIn`, tell the user.
- Refuse a document with unsaved changes.
- Read the status before and after, and report the status, not the return of the call.
- Never call `FetchFile` for an open document: it replaces the file, and Inventor keeps the old model in memory.

A check in tool must also show each new referenced file, which goes in without a request, say that unsaved changes are
saved, and compare the references and the BOM in the vault after the call.

## The routes

**The COM object.** `ApplicationAddIn.Automation` is an `IVaultApplication` from `interop.vaultaddinlib.dll` in the `Bin`
folder of Inventor. Late binding fails with `TYPE_E_LIBNOTREGISTERED`, so load that assembly.

| Member of `FileUtility` | Result |
| --- | --- |
| `CheckFileStatus` | No dialog. Works when not signed in. It finds the file through the active project, so with a project that is not a Vault project it gives `kStatusNotInVault` |
| `CheckOutFile` | One file, no children, no dialog |
| `FetchFile` | Works, but see above |

**The ribbon commands** (`VaultCheckinTop`, `VaultCheckoutTop`, `VaultUndoCheckoutTop`, `VaultAddFiles`). Use
`Execute2(false)`, never `Execute2(true)`, which holds the call until the last dialog closes. A disabled command does
nothing and gives no error. `Undo Check Out` discards local changes by default, also when they are saved.

**The .NET classes** in `Autodesk.DataManagement.Addin.Vault.dll` have no documentation, and an update can change them:

| Class | Release | Result |
| --- | --- | --- |
| `FileOperations.Checkin` | 2027 | References and BOM correct. `IncludeChildren` false still added new referenced files. Saved unsaved changes with no question |
| `FileOperations.Checkout` | 2027 | A result for each file |
| `DataController.CheckOut` | 2025, 2027 | Works |
| `DataController.UndoCheckOut` | 2025, 2027 | On 2027 it kept the local change, so the file was not the same as the vault version |
| `DataController.CheckIn` | 2025 | Reports success with **no BOM**. The caller must give it (`CheckInParam.Bom`) |

## The dialogs

- The way to start a command decides the owner. `Check In Error` from `Execute2(false)` has the main window as its owner
	and disables it. From `Execute2(true)` it has no owner, and the main window stays enabled. So `BlockingDialogs` also
	looks for a titled `#32770` window with no owner on the main thread. `Vault Validation Results`, which opened when a
	snippet set `VaultVirtualPath`, has no owner either.
- Both paint their message in an owner-drawn list box, so no API gives the text.
- `inventor_dialogs` does not read the file names in the list of a check in, so it cannot show what OK adds.
- `Updating file status from the vault` is a progress dialog that closes by itself. The server reported it as a block
	while the snippet completed, so read the state before a retry.

## Not checked

A check in that fails in part (ex. a file that another user checked out, or a name that the vault has already), the BOM
after a second check in with `FileOperations`, the tools of Autodesk's server, and the iLogic functions for Vault.

## Project setup

Setting `DesignProject.ContentCenterPath` on a new Vault project made `VaultServer`, `VaultName` and `VaultVirtualPath`
fail with E_FAIL, and its Vault commands stayed disabled (2027).
