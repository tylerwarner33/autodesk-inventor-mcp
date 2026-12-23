---
name: Model Viewer
description: How the viewer panel loads a model with no HTTP - the SVF export, the two workarounds in the Autodesk Viewer, and what to check before a new viewer version
triggers:
  - Editing src/viewer.ts or src/aps.ts in TylerWarner.InventorMcp.UI, ModelViewer.cs, InventorTool.Viewer.cs or ViewerExports.cs
  - Changing the pinned version of the Autodesk Viewer
  - A model that does not load, or loads and shows nothing
globs:
  - "Source/TylerWarner.InventorMcp.UI/src/**"
  - "Source/TylerWarner.InventorMcp.Server/McpTools/*Viewer*.cs"
---

For the user, see `Docs/Tools.md`, "See a model in the viewer". The decision is in `Docs/Architecture.md`, "Safety".

## The export

- The add-in "Translator: SVF" (class ID `{C200B99B-B7DD-4114-A5E9-6557AB5ED8EC}`) is in 2025, 2026 and 2027, not in 2024.
	It is hidden and does not load at the start, so call `Activate()` first.
- It writes SVF1 only. SVF2 comes only from the Model Derivative service.
- The model is in `<folder>\output\1\`. The viewer does not read `properties.db`, `lmv.log`, `bubble.json` or the
	`.collaboration` file, so the file tool does not send them.
- The file count grows with the unique geometry (`N.pf`), not with the occurrences. A large assembly with many `N.pf` files
	was not checked.

## How the page gives the viewer its files

The server opens no port, and an MCP App can reach only the hosts in its resource policy. So the page registers a
`MessagePort` for the protocol `inventor:` with `Autodesk.Viewing.Private.ViewingService.registerProtocolPort`. The viewer
then sends `{ operation: "READ_FILE", url }` to the port, and the page answers `{ url, buffer }` or `{ url, error }`.

Two workarounds. Without them the model does not load:

1. **Workers.** The viewer does not give the port to the workers that read the geometry, and the load fails after 46 s
	with error 7. The page replaces `window.Worker` with a class that calls the viewer's `forwardProtocolHandlerToWorker`.
2. **Gzip.** The `.pf` and `.pack` files are gzip. Through the port the viewer inflates only `.gz` and `.f2d` files, and
	the model then loads and shows nothing. The page inflates the others with `DecompressionStream`.

Not possible: a local HTTP server (a port), a service worker (the origin belongs to the host), and `blob:` URLs (the SVF
file names its other files with relative URLs). No public API gives the viewer file bytes. The Scene API cannot load an
SVF.

## Viewer v8

- The preview is `viewer3D-v8.min.js` under the v7 path, and `7.133.0` reports `7.133.0-v8-preview`. At general
	availability, v8 moves to `/viewers/8.*`. Autodesk said that v8 becomes the default on February 1, 2027.
- `Autodesk.Viewing.Initializer` returns a promise. The v7 callback form never calls back.
- v8 needs a secure context, which the panel origin of Claude Desktop is. `env: "Local"` needs no token and no APS app.
- `setTheme` changes only the controls. `setBackgroundColor` sets the 3D background, and a model load sets it back, so
	set it again after the load.

## Before you change the pinned version

1. Check that `registerProtocolPort` and `forwardProtocolHandlerToWorker` still exist. The page shows an error if not.
2. Change the version and both pinned SHA-384 hashes.
3. Load a part and an assembly in Claude Desktop, in the light and the dark theme.
