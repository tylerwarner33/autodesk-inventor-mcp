# Vault Check In From Inventor: Can a Tool Do It?

Run on Autodesk Inventor 2025.4 and 2027.2 with the Vault add-in (`Inventor Vault`), each signed in to a test vault by
the user. Inventor 2026 was not tested. Each check used new files that were made for the test.

The question was whether a tool can check the active document in, check it out, and undo the check out through the
Vault add-in.

**Decision:** the server detects the Vault dialogs that have no owner, and `inventor_vault_status` reads the status. No
tool checks a file in or out, and none undoes a check out.

## Recommendation

**Do not build a check in tool now.** No route is supported by Autodesk, runs with no dialog, and works on each
release:

- The ribbon commands always show a dialog, and they do not tell if the user pressed OK or Cancel.
- The supported COM object of the add-in has no check in.
- The .NET class that checks in with no dialog on 2025 reports success and **drops the BOM** of the assembly.
- The .NET class that does it correctly is only in the 2027 add-in and has no documentation. Autodesk's own MCP server
  for Inventor 2027 has `checkin` and `checkout` tools. Use that server on 2027, in place of a copy of its tools.

| Item | Route | Decision |
| --- | --- | --- |
| Detect the Vault dialogs that have no owner window (see "Dialogs") | Server | Built |
| `inventor_vault_status`: the Vault status of files. Reads only | `IFileUtility.CheckFileStatus` | Built |
| `inventor_vault_check_out`: check out the files that the user names | `IFileUtility.CheckOutFile` | Not built. It can work on 2025 and 2027, but the user checks files out |

Check in, check out and undo check out stay with the user, in the Vault tab.

### The rule that a check out tool changes

Two skills tell the model to never check files in or out of Vault:

- `Source/InventorMcp.Server/Skills/file-tools/SKILL.md`, the active project section.
- `Source/InventorMcp.Server/Skills/safe-template-edit/SKILL.md`, steps 8 and 9.

A check out tool changes the "out" half of that rule, so the same pull request must change both skills. The "in" half stays. The
ban on checking test copies into Vault also stays.

### Safeguards for a check out tool

- Show the user the list of files, the server and the vault, and wait for a yes. Vault can sign in by itself at the
  start of Inventor, so the connected vault can be one that the user did not choose in this session.
- Never sign in. When the status is `kStatusNotLoggedIn`, tell the user.
- Read the status before and after. Report the status, not the return of the call.
- Refuse a document with unsaved changes.
- Never call `FetchFile` for an open document (see "The COM object").
- Never use `Execute2(true)` for a Vault command.

If a check in tool is built later, it must also show the full file list (new referenced files go in without a request),
say that unsaved changes are saved, and compare the references and the BOM in the vault after the call.

## Method

A snippet through `inventor_eval_csharp` posted each command with `Execute2(false)`, and a second call read the result.
The dialogs were read with `inventor_dialogs` and with UI Automation from outside Inventor. After each step, the
version, the check out state, the file associations and the BOM were read from the vault through the web services of the
add-in's own connection.

## The ribbon commands

`VaultCheckinTop`, `VaultCheckoutTop`, `VaultUndoCheckoutTop` and `VaultAddFiles`:

| Check | Result |
| --- | --- |
| Dialog | Each command shows its own dialog. No way to skip it was found |
| `Execute2(true)` | Holds the call until the last dialog closes. It returns with no error after a cancel too |
| `Execute2(false)` | Returns at once. Use this one |
| A disabled command | `Execute2` does nothing and gives no error. `Enabled` can be out of date until the ribbon refreshes |
| The end of a command | `ButtonDefinition.OnExecute` and `UserInputEvents.OnTerminateCommand` fire when the dialog closes, after OK and after Cancel |
| Success | Only the vault tells it. `CheckFileStatus` and the read-only attribute of the file agree with the vault |

What the dialogs do by default:

| Dialog | Default |
| --- | --- |
| `Check In` | Takes the document and each new or checked out file that it references. The first check in also takes the `.ipj` |
| `Check Out` (from a drawing, on 2025) | Took the drawing, the assembly and the parts |
| `Undo Check Out` | `Replace working copies` is on. It discards local changes, also when they are saved |
| `Add Files` | Says "There are no files to add." when the active file is in the vault |

After a check out, the dialog `Properties out of date` can ask a question for each file.

## The COM object

`ApplicationAddIn.Automation` is an `IVaultApplication` from `interop.vaultaddinlib.dll`, in the `Bin` folder of
Inventor. Late binding fails with `TYPE_E_LIBNOTREGISTERED`, so load that assembly. The members are the same in 2025 and 2027.

| Member of `FileUtility` | Result |
| --- | --- |
| `CheckFileStatus` | Works, also when not signed in (`kStatusNotLoggedIn`). No dialog |
| `CheckOutFile` | Works. One file, no children. No dialog, and no `Properties out of date` question |
| `FetchFile` (2027 only tested) | Works. With the document open, it replaces the file on disk, and Inventor keeps the old model in memory |

It has no check in and no undo check out.

`CheckFileStatus` finds the file through the workspace of the active project. With a project that is not a Vault
project, a file that is in the vault gives `kStatusNotInVault`. So `inventor_vault_status` gives the active project too.

## The .NET classes of the add-in

These classes are public in `Autodesk.DataManagement.Addin.Vault.dll`, but they have no documentation. An update of Inventor can change them.

| Class | Release | Result |
| --- | --- | --- |
| `FileOperations.Checkin` | 2027 | No dialog, and a result for each file. The references and the BOM were correct. `IncludeChildren` false still added 3 new referenced files. It saved unsaved changes without a question |
| `FileOperations.Checkout` | 2027 | No dialog, and a result for each file |
| `DataController.CheckOut` | 2025, 2027 | No dialog |
| `DataController.UndoCheckOut` | 2025, 2027 | No dialog. On 2027 it kept the local change, so the file on disk was not the same as the vault version, and the file became read-only. The ribbon stayed out of date |
| `DataController.CheckIn` | 2025 | No dialog. It reported success. The new version had the references and **no BOM**. The caller must supply the BOM (`CheckInParam.Bom`) |

The check in with the ribbon command, on the same 2025 assembly, before and after the `DataController` version, stored the BOM.

## Assembly and drawing

The test was an assembly with 2 new parts (one of them placed twice) and a drawing of the assembly. One check in from
the drawing added all 4 files. The vault had the references from the drawing to the assembly and from the assembly to
each part, and the BOM had the quantities 2 and 1. The route was `FileOperations.Checkin` on 2027, and the ribbon command on 2025.

## Dialogs

- The 4 command dialogs and `Properties out of date` disable the main window, so `inventor_dialogs` reports them. It
  does not read the names in the file list, so a client cannot show the user what a click on OK adds.
- **The way to start a command decides the owner.** `Check In Error` (the project folder is not mapped) was opened in
  both ways on 2027:

	| Command | Owner of the dialog | Main window |
	| --- | --- | --- |
	| `Execute2(false)` | The main window | Disabled |
	| `Execute2(true)` | None | Enabled |

  The second one was not found by the test on the main window alone, and the call waited until a person closed the
  dialog. So the server also looks for a `#32770` window with no owner on the thread of the main window.
- `Vault Validation Results` also had no owner. It opened when a snippet set `VaultVirtualPath`.
- Both dialogs paint their message in an owner-drawn list box, so no window API gives the text. The server gives the
  title and the buttons, and says that it cannot read the text.
- `Updating file status from the vault` is a progress dialog that closes by itself. The server reported it as a blocking
  dialog while the snippet completed. Read the state before a retry.

## Autodesk's MCP server on 2027

Inventor 2027.2 has `InvMcpStdio.exe`, which answers an MCP client that is not from Autodesk. Its tool list has
`checkin`, `checkout`, `get-file-status` and `download-files`, and no undo check out. Only the list was read. No tool was called.

## Project setup

Setting `DesignProject.ContentCenterPath` on a new Vault project made `VaultServer`, `VaultName` and `VaultVirtualPath`
fail with E_FAIL, and the Vault commands of that project stayed disabled. This was checked on 2027.

## Not checked

- Inventor 2026.
- The tools of Autodesk's MCP server, live.
- A check in that fails in part, ex. a file that another user checked out, a lifecycle state that locks the file, or a
  file name that the vault has already.
- The BOM after a second check in with `FileOperations`.
- The iLogic functions for Vault (`iLogicVault`).
