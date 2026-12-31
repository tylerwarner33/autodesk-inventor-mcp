// The model viewer of the TylerWarner Inventor MCP server: a part or an assembly in the Autodesk Viewer v8.
// inventor_view shows this page with the document. Nothing is exported or loaded until the user clicks Load.
// All data goes into the page through textContent, never as HTML.
// The keys and the tool names must match McpTools/ModelViewer.cs in the server.

import {
	App,
	applyDocumentTheme,
	applyHostFonts,
	applyHostStyleVariables,
	type McpUiHostContext,
} from "@modelcontextprotocol/ext-apps";

import { connectFiles, loadViewer, modelUrl, type GuiViewer } from "./aps";

/** The document to show, from the result `_meta` of inventor_view. */
interface ViewRequest {
	document: string;
	documentName: string;
	type: string;
	components: number | null;
	referencedFiles: number | null;
	/** True when no Inventor runs and the server has no export to show, so the button must start one. */
	startsInventor: boolean;
	/** The Inventor process that holds the document. Null when no Inventor runs, and in a result of an older server. */
	processId: number | null;
	/** The Inventor release that had the document open, or null in a result of an older server. */
	release: number | null;
	/** The id of this panel, the same when the host builds the panel again. Null in a result of an older server. */
	viewId: string | null;
}

/** The result of inventor_view_export. */
interface ExportResult {
	exportId: string;
	entry: string;
	files: number;
	bytes: number;
	exportMilliseconds: number;
	/** The time of the export, as an ISO 8601 text. */
	exportedAt: string;
	/** True when the model did not change after the earlier export, and the server sent that export. */
	reused: boolean;
}

const ViewerKey = "inventormcp/viewer";
const ReleaseKey = "inventormcp/viewer-release";
const ViewIdKey = "inventormcp/viewer-id";
const ExportTool = "inventor_view_export";
const FileTool = "inventor_view_file";

/** How long the panel waits for an export. The library stops after 60 s, but a large assembly or a start of Inventor can take longer. */
const ExportTimeout = 10 * 60 * 1000;

/** The errors that mean that the Inventor with the model is gone, so the panel offers to start one. */
const NoInventorCodes = new Set(["inventor-not-running", "release-required", "instance-required"]);

function element<T extends HTMLElement>(id: string): T {
	const found = document.getElementById(id);

	if (found === null) {
		throw new Error(`The viewer page has no element '${id}'.`);
	}

	return found as T;
}

const page = {
	request: element("request"),
	document: element("document"),
	facts: element("facts"),
	load: element<HTMLButtonElement>("load"),
	cancel: element<HTMLButtonElement>("cancel"),
	viewer: element("viewer"),
	status: element("status"),
};

function showStatus(text: string): void {
	page.status.textContent = text;
}

function errorText(error: unknown): string {
	return error instanceof Error ? error.message : String(error);
}

function isRecord(value: unknown): value is Record<string, unknown> {
	return typeof value === "object" && value !== null;
}

function readRequest(value: unknown, release: unknown, viewId: unknown): ViewRequest | null {
	return isRecord(value) && typeof value.document === "string" && typeof value.documentName === "string" && typeof value.type === "string"
		? {
			document: value.document,
			documentName: value.documentName,
			type: value.type,
			components: typeof value.components === "number" ? value.components : null,
			referencedFiles: typeof value.referencedFiles === "number" ? value.referencedFiles : null,
			startsInventor: value.startsInventor === true,
			processId: typeof value.processId === "number" ? value.processId : null,
			release: typeof release === "number" ? release : null,
			viewId: typeof viewId === "string" ? viewId : null,
		}
		: null;
}

/** The text of the first text block of a tool result, or "". */
function firstText(result: { content?: unknown }): string {
	const block = Array.isArray(result.content) ? (result.content as unknown[])[0] : undefined;

	return isRecord(block) && block.type === "text" && typeof block.text === "string" ? block.text : "";
}

/** A failed tool call: the error code and the message of its result. The message is written for the model. */
class ToolFailure extends Error {
	constructor(readonly code: string, message: string) {
		super(message);
	}
}

/** The failure of a tool result: the "error" and "message" of its JSON, or its text. */
function failure(result: { content?: unknown }): ToolFailure {
	const text = firstText(result);

	try {
		const json: unknown = JSON.parse(text);

		if (isRecord(json) && typeof json.message === "string") {
			return new ToolFailure(typeof json.error === "string" ? json.error : "", json.message);
		}
	} catch {
		// The text is not JSON. It is the message.
	}

	return new ToolFailure("", text || "No message from the server.");
}

/**
 * The text for the user of a failed Load. The message of a tool result tells the model what to do (ex. "call
 * inventor_start"), which a person in the panel cannot do, so each known code gets the next step for the user.
 */
function failureForUser(error: unknown): string {
	if (error instanceof ToolFailure === false) {
		return `The model could not load: ${errorText(error)}`;
	}

	const retry = "Then click Load again.";

	switch (error.code) {
		case "inventor-not-running":
		case "addin-not-deployed":
			return `The export needs Inventor, and the Inventor release that this chat uses is not running. Start it, or ask Claude to start it. ${retry}`;
		case "release-required":
		case "instance-required":
			return "More than one Inventor runs, and the one that had this model is closed. Ask Claude to show the model again.";
		case "inventor-starting-or-no-bridge":
			return `Inventor is still starting. Wait until it is ready. ${retry}`;
		case "blocked-by-dialog":
			return `A dialog in Inventor blocks the export. Close it in Inventor. ${retry}`;
		case "inventor-not-responding":
			return "Inventor does not respond. Ask Claude what to do.";
		case "inventor-busy":
			return `Inventor is busy. Wait until it is free. ${retry}`;
		case "not-found":
		case "no-active-document":
			return `Inventor cannot find the model. Open it in Inventor, or ask Claude to show the model again. ${retry}`;
		default:
			return `The model could not load: ${error.message}`;
	}
}

/** The time of an export for the status: the time of day, with the date when the export is from another day. */
function exportTime(isoText: string): string {
	const time = new Date(isoText);
	const sameDay = time.toDateString() === new Date().toDateString();

	return sameDay
		? time.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
		: time.toLocaleString([], { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" });
}

/** A name from a file is data, so it goes into text for the model quoted, on one line, and cut to a sane length. */
function quoted(name: string): string {
	const line = name.replace(/\s+/g, " ").trim();

	return JSON.stringify(line.length > 200 ? `${line.slice(0, 200)}...` : line);
}

function sizeText(bytes: number): string {
	return bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

function base64ToBytes(text: string): Uint8Array<ArrayBuffer> {
	const binary = atob(text);
	const bytes = new Uint8Array(binary.length);

	for (let index = 0; index < binary.length; index++) {
		bytes[index] = binary.charCodeAt(index);
	}

	return bytes;
}

const app = new App({ name: "inventor-mcp-viewer", version: "1.0.0" });

let request: ViewRequest | null = null;
let viewer: GuiViewer | null = null;

/** The viewer has two parts to theme: its GUI (a class on its container) and the 3D canvas, which is not CSS. */
function applyViewerTheme(): void {
	if (viewer === null) {
		return;
	}

	viewer.setTheme(document.documentElement.dataset.theme === "dark" ? "dark-theme" : "light-theme");

	// The browser resolves any form of the host color (ex. light-dark()) to rgb(), the only form the viewer takes.
	const [red = 255, green = 255, blue = 255] = (getComputedStyle(document.body).backgroundColor.match(/[\d.]+/g) ?? []).map(Number);
	viewer.setBackgroundColor(red, green, blue, red, green, blue);
}

function applyHostContext(context: McpUiHostContext | undefined): void {
	if (context?.theme !== undefined) {
		applyDocumentTheme(context.theme);
	}

	if (context?.styles?.variables !== undefined) {
		applyHostStyleVariables(context.styles.variables);
	}

	if (context?.styles?.css?.fonts !== undefined) {
		applyHostFonts(context.styles.css.fonts);
	}

	// viewer.css makes the viewer fill the height of the larger mode.
	if (context?.displayMode !== undefined) {
		document.documentElement.dataset.displayMode = context.displayMode;
	}

	applyViewerTheme();
}

async function readFile(exportId: string, path: string): Promise<Uint8Array<ArrayBuffer>> {
	const result = await app.callServerTool({ name: FileTool, arguments: { exportId, path } });

	if (result.isError === true) {
		throw failure(result);
	}

	return base64ToBytes(firstText(result));
}

/**
 * Exports the model in the Inventor process that inventor_view used. The host can send this call to a second server
 * process, which does not know the Inventor that the chat uses.
 */
async function exportModel(shown: ViewRequest, source: "running" | "start" | "earlier"): Promise<ExportResult> {
	const result = await app.callServerTool({
		name: ExportTool,
		arguments: {
			documentName: shown.documentName,
			...(shown.processId === null ? {} : { processId: shown.processId }),
			...(shown.viewId === null ? {} : { viewId: shown.viewId }),
			...(source === "start" ? { release: shown.release, startInventor: true } : {}),
			...(source === "earlier" ? { reopen: true } : {}),
		},
	}, { timeout: ExportTimeout });

	if (result.isError === true) {
		throw failure(result);
	}

	const json: unknown = JSON.parse(firstText(result));

	if (isRecord(json) && typeof json.exportId === "string" && typeof json.entry === "string") {
		return {
			exportId: json.exportId,
			entry: json.entry,
			files: typeof json.files === "number" ? json.files : 0,
			bytes: typeof json.bytes === "number" ? json.bytes : 0,
			exportMilliseconds: typeof json.exportMilliseconds === "number" ? json.exportMilliseconds : 0,
			exportedAt: typeof json.exportedAt === "string" ? json.exportedAt : "",
			reused: json.reused === true,
		};
	}

	throw new Error("The export gave no model.");
}

/** True after the panel offered to start Inventor, so the next click permits it. */
let mayStartInventor = false;

/**
 * Exports from an Inventor that runs. When none has the model and the user permitted it, a hidden Inventor starts for
 * the export. The running one comes first, because the user can have opened the model since the offer.
 */
async function exportOrStart(shown: ViewRequest): Promise<ExportResult> {
	try {
		return await exportModel(shown, "running");
	} catch (error) {
		if (mayStartInventor === false || needsInventor(shown, error) === false) {
			throw error;
		}
	}

	showStatus(`Starting a hidden Inventor ${shown.release} to export ${shown.document}. This can take a minute...`);

	return exportModel(shown, "start");
}

function needsInventor(shown: ViewRequest, error: unknown): boolean {
	return shown.release !== null && error instanceof ToolFailure && NoInventorCodes.has(error.code);
}

/** Changes Load to a button that also starts Inventor, so the user does not have to go back to the chat. */
function offerStart(shown: ViewRequest, reason: string): void {
	mayStartInventor = true;
	page.load.textContent = "Start Inventor and Load";
	showStatus(`${reason} "Start Inventor and Load" starts a hidden Inventor ${shown.release} for the export, and closes it after. It shows the model as it was last saved.`);
}

/**
 * Loads the model again after the host built the panel again, ex. when the user comes back to the chat. It uses the
 * export from before, so it needs no Inventor and no click: the user clicked Load in this panel already.
 */
async function restore(shown: ViewRequest): Promise<void> {
	let exported: ExportResult;

	try {
		exported = await exportModel(shown, "earlier");
	} catch (error) {
		if (error instanceof ToolFailure && error.code === "model-changed" && page.load.disabled === false) {
			showStatus(error.message);
		}

		// The user did not load it, or the server started again since. The panel waits for a click.
		return;
	}

	// A chat can have many of these panels, and each viewer takes graphics memory.
	await inView();

	if (page.load.disabled === false) {
		await load(shown, exported);
	}
}

/** Waits until the user can see the panel. */
function inView(): Promise<void> {
	return new Promise((resolve) => {
		const observer = new IntersectionObserver((entries) => {
			if (entries.some((entry) => entry.isIntersecting)) {
				observer.disconnect();
				resolve();
			}
		});
		observer.observe(document.body);
	});
}

async function load(shown: ViewRequest, earlier: ExportResult | null = null): Promise<void> {
	const started = performance.now();
	page.load.disabled = true;
	page.cancel.disabled = true;

	try {
		if (earlier === null) {
			showStatus(`Exporting ${shown.document} in Inventor...`);
		}

		const exported = earlier ?? await exportOrStart(shown);

		showStatus(`Loading the Autodesk Viewer (${exported.files} files, ${sizeText(exported.bytes)})...`);
		const viewing = await loadViewer();
		connectFiles(viewing, (path) => readFile(exported.exportId, path));
		await viewing.Initializer({ env: "Local", useCredentials: false, optOutTrackingByDefault: true, renderer: "webgpu" });

		page.request.hidden = true;
		page.viewer.hidden = false;
		viewer = new viewing.GuiViewer3D(page.viewer, { theme: document.documentElement.dataset.theme === "dark" ? "dark-theme" : "light-theme" });
		viewer.start();

		// Loading a model applies its light preset, which sets the background, so the theme is applied again after it.
		viewer.addEventListener(viewing.GEOMETRY_LOADED_EVENT, () => {
			applyViewerTheme();
			const loaded = `${shown.document}: ${exported.files} files, ${sizeText(exported.bytes)}, loaded in ${((performance.now() - started) / 1000).toFixed(1)} s.`;
			showStatus(exported.reused ? `${loaded} No changes since the export from ${exportTime(exported.exportedAt)}.` : loaded);

			if (earlier !== null) {
				// The model knows it from the first load.
				return;
			}

			app.updateModelContext({
				content: [{
					type: "text",
					text: exported.reused
						? `The user loaded the document ${quoted(shown.document)} in the viewer panel, from the export at ${exported.exportedAt}, because the model did not change after it.`
						: `The user loaded the document ${quoted(shown.document)} in the viewer panel.`,
				}],
			}).catch(() => {
				// The host has no model context. The panel shows the model.
			});
		});

		viewer.loadModel(modelUrl(exported.entry), {}, () => showStatus(`Loading ${shown.document}...`), (code, message) =>
			{
				// The failed viewer goes away and the request is shown again, so the user can click Load again.
				showStatus(`The viewer could not load the model (${code}): ${message}`);
				viewer?.finish();
				viewer = null;
				page.viewer.hidden = true;
				page.request.hidden = false;
				page.load.disabled = false;
				page.cancel.disabled = false;
			});
	} catch (error) {
		if (needsInventor(shown, error)) {
			offerStart(shown, shown.processId === null ? "No Inventor that can open this model is running." : "The Inventor that had this model is closed.");
		} else {
			showStatus(failureForUser(error));
		}

		page.load.disabled = viewer !== null;
		page.cancel.disabled = viewer !== null;
	}
}

/**
 * Asks the host to show the viewer in its larger mode, so it stays in view while the chat goes on. Claude Desktop
 * shows "fullscreen" as the pane beside the chat, the same as its Expand view button. It is asked on the click of
 * Load, because a host grants a change of the mode only after an action of the user. A host that does not offer the
 * mode keeps the viewer in the chat.
 */
function expandView(): void {
	const context = app.getHostContext();

	if (context?.displayMode === "fullscreen" || context?.availableDisplayModes?.includes("fullscreen") !== true) {
		return;
	}

	app.requestDisplayMode({ mode: "fullscreen" }).catch(() => {
		// The host refused the mode. The viewer stays in the chat.
	});
}

page.load.addEventListener("click", () => {
	if (request !== null) {
		expandView();
		void load(request);
	}
});

// Cancel exports nothing. The model does not see the panel, so a host that supports it gets the answer as context.
page.cancel.addEventListener("click", () => {
	page.load.disabled = true;
	page.cancel.disabled = true;
	showStatus("Canceled. Nothing was exported or loaded.");
	app.updateModelContext({
		content: [{ type: "text", text: `The user canceled the viewer for the document ${request === null ? "\"the model\"" : quoted(request.document)}. Nothing was exported.` }],
	}).catch(() => {
		// The host has no model context. The panel shows that the user canceled.
	});
});

// The handlers are set before connect, because the host can send the result as soon as the handshake ends.
app.ontoolresult = (result) => {
	const meta: Record<string, unknown> = result._meta ?? {};
	request = readRequest(meta[ViewerKey], meta[ReleaseKey], meta[ViewIdKey]);

	if (request === null) {
		showStatus(result.isError === true ? failure(result).message : "No model to show.");
		return;
	}

	page.document.textContent = request.document;
	const kind = request.type === "assembly" ? "Assembly" : "Part";
	page.facts.textContent = request.type === "assembly" && request.components !== null
		? `Assembly, ${request.components} components, ${request.referencedFiles ?? 0} referenced files.`
		: `${kind}.`;
	page.request.hidden = false;
	page.load.disabled = false;
	page.cancel.disabled = false;

	if (request.startsInventor && request.release !== null) {
		offerStart(request, "Inventor is not running.");
	} else {
		showStatus("Nothing loads until you click Load.");
	}

	if (request.viewId !== null) {
		void restore(request);
	}
};

app.onhostcontextchanged = (context) => applyHostContext(context);

applyDocumentTheme(window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");

// autoResize (on by default) reports the height each time the content changes, so the host shows no scroll bar.
app.connect()
	.then(() => {
		applyHostContext(app.getHostContext());
		showStatus("Waiting for the call...");
	})
	.catch((error: unknown) => showStatus(`The viewer could not connect to the host: ${errorText(error)}`));
