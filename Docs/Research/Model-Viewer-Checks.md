# Model Viewer Checks

The checks behind `inventor_view` (`Docs/Tools.md`, "See a model in the viewer"), run on 2026-12-17 and 2026-12-18
with Inventor 2025, Claude Desktop on Windows 11, and a headless Edge test host.

The checks used a probe: a small stdio MCP server in Node.js and a plain HTML page, outside this repository. The server
now does what the probe did.

## Can Inventor export SVF

Yes, with the SVF translator add-in that Inventor installs:

| Fact | Value |
| --- | --- |
| Add-in | "Translator: SVF" (Autodesk Internal SVF Translator), `SVFTrans.dll`, class ID `{C200B99B-B7DD-4114-A5E9-6557AB5ED8EC}` |
| Releases | 2025, 2026 and 2027 have it. 2024 does not. |
| Load | `LoadOnStartUp` 0 and `Hidden` 1, so the export calls `Activate()` first |
| Options | `GeometryType` 1, `EnableExpressTranslation` false, `SVFFileOutputDir`, `ExportFileProperties` true, `ObfuscateLabels` false. `HasSaveCopyAsOptions` gives only `EnableExpressTranslation` and `ExportDecal`, and accepts the others. |
| Output | SVF1 only. SVF2 is made only by the Model Derivative service. |
| Layout | `<folder>\output\bubble.json`, and the model in `<folder>\output\1\` (`model.svf`, `0.pf`, `FragmentList.pack`, `objects_*.json.gz`, `properties.db` and others) |

| Model | Export | Files that the viewer read | Size |
| --- | --- | --- | --- |
| A part, 8 faces | 191 ms | 16 | 16 KB |
| An assembly, 40 occurrences of 2 parts | 228 ms | 16 | 30 KB |

An occurrence adds a transform to `FragmentList.pack`, not a mesh, so the file count grows with the unique geometry,
not with the occurrences. A large model gets more `N.pf` geometry files. The viewer does not read `properties.db`,
`lmv.log`, `bubble.json` or the `.collaboration` file, so the file tool does not send them.

## How the panel gives the viewer its files

The panel cannot fetch the files over HTTP: the server opens no port, and an MCP App can reach only the hosts in its
resource policy. The viewer has an internal file service, `Autodesk.Viewing.Private.ViewingService`, with
`registerProtocolPort(protocol, port)`:

- It refuses `http`, `https` and `file`. Any other protocol (here `inventor:`) is allowed.
- For a URL with a registered protocol, the viewer sends `{ operation: "READ_FILE", url }` to the `MessagePort` in place
	of a request. The answer is `{ url, buffer }`, or `{ url, error: { message, stack } }`.
- The URLs in the SVF file are relative, so each file of the model comes to the same port.

Two workarounds were necessary. Without them, the model does not load:

1. **Workers.** The viewer reads the 3D geometry in pool workers. It gives the port to a worker only when its internal
	`createWorker` gets `true`, which only the property and 2D workers get. The pool worker then sent a real request for
	`inventor://...`, and the load failed after 46 s with error 7. The page replaces `window.Worker` with a class that
	calls the viewer's own `forwardProtocolHandlerToWorker` for each worker. The worker code already handles the port.
2. **Gzip.** The geometry files (`.pf`, `.pack`) are gzip on disk. Over HTTP the worker inflates any gzip response.
	Through the port the viewer inflates only `.gz` and `.f2d` files. Without the fix the model loaded, with the right
	bounds and fragment count, and showed nothing. The page inflates the other gzip files with `DecompressionStream`.

### Is there a public API for this

No. The v8 announcement ([APS Viewer v8 preview is here](https://aps.autodesk.com/blog/aps-viewer-v8-preview-here))
and the Scene API post ([Introducing the Scene API](https://aps.autodesk.com/blog/introducing-scene-api-aps-viewer))
document no way to give the viewer file bytes. The Scene API builds geometry in code, and cannot load an SVF. Other
ways were not possible:

| Way | Why not |
| --- | --- |
| A local HTTP server | Out of the scope of the server, and the panel's policy would need `http://localhost`. |
| A service worker | The panel's origin belongs to the host, and the server cannot serve a script there. |
| `blob:` or `data:` URLs | The SVF file names its other files by relative URLs, which a `blob:` URL cannot resolve, and the policy of the host would need `blob:` in `connect-src`. |

So the page uses the internal functions, and the viewer version is pinned (`7.133.0`) so that an update cannot change
them with no check. The page checks that both functions exist, and shows a clear error if not.

## Viewer v8

- The preview is `viewer3D-v8.min.js` and `style-v8.min.css` under the v7 path. The blog gives `7.*`. The pinned path
	`7.133.0` serves the same file, which reports `LMV_VIEWER_VERSION` `7.133.0-v8-preview`.
	`7.133.0-v8-preview` and `8.*` as a path give 404 today. At general availability, v8 moves to `/viewers/8.*`.
- `Autodesk.Viewing.Initializer` returns a promise. The v7 callback form logs an error and never calls back.
- v8 needs a secure context. The Desktop panel origin is `https://<hash>.claudemcpcontent.com`, which is one.
- The blog says that the preview is API-stable until general availability, and that v8 becomes the default on
	February 1, 2027.
- `env: "Local"` turns off the authentication, so the viewer needs no token and no APS app.
- `setTheme` changes only a class on the viewer container (`dark-theme`, `light-theme`, `bim-theme`, `acs-theme`).
	The 3D background is not CSS: `setBackgroundColor` sets it, and a model load sets it again from the light preset.
	The viewer GUI uses no `<button>` element, so the panel's button style does not change it.

## Results in Claude Desktop

| Model | Files | Time from the panel start to the geometry |
| --- | --- | --- |
| The Autodesk "shaver" sample (MIT), 11 files, 5 MB inflated | 11 | 2.05 s with an empty cache |
| The part above | 16 | about 0.9 s |
| The assembly above | 16 | 0.77 to 0.92 s |

- A file tool call took about 10 to 60 ms. The largest file, 635 KB (850 KB as base64), passed with no error.
- No policy violation with only the three Autodesk hosts in `resourceDomains` and `connectDomains`.
- In one run Desktop sent the panel's calls to a second server process, and in later runs to the same process. The
	export folder name is the only state, so both work.
- The theme: Desktop sends `--color-background-primary` as `light-dark(rgba(255, 255, 255, 1), rgba(48, 48, 48, 1))`,
	and on a theme change it sends only the `theme`. The page must set `color-scheme` for `light-dark()` to pick the
	right color. `applyDocumentTheme` of `@modelcontextprotocol/ext-apps` sets it.

## Not checked

- A large assembly with many `N.pf` files.
- Whether v8 used WebGPU or its WebGL fallback in Desktop.
