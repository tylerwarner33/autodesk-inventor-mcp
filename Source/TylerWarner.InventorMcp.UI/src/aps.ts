// The Autodesk Viewer v8, loaded from the Autodesk CDN, with the model files from the server in place of HTTP.
// The viewer reads a model URL with a protocol of its own (here inventor://) through a MessagePort that the page owns,
// so each file comes from a tool call. See Docs/Tools.md, "See a model in the viewer", and
// Docs/Research/Model-Viewer-Checks.md, which also gives the reasons for the two workarounds below.

/**
 * The pinned viewer. The v8 preview is "viewer3D-v8.min.js" under the v7 path, and this version reports
 * "7.133.0-v8-preview". A pinned version keeps a viewer update from changing the internal API that the page uses.
 */
export const ViewerVersion = "7.133.0";

const ViewerBase = `https://developer.api.autodesk.com/modelderivative/v2/viewers/${ViewerVersion}/`;

// Subresource Integrity (SRI) hashes of the decoded bytes of the two files of ViewerVersion. A change of ViewerVersion
// needs new hashes, or the browser refuses both files. The viewer script loads its worker script (lmvworker.min.js)
// from the same CDN, and SRI does not cover that script.
const ScriptIntegrity = "sha384-sjoT5PclAJ3tSC+f44sQxDW5cy9L77x0uzBUA3HCVf1J3LdyB7ixEHc2+xrqJG/U";
const StyleIntegrity = "sha384-6ms5MIc7NsuCG+eEWK9u5ENIOQkGO6ldxxiAUps8obrC7Fl99MN6rVCUT8AFWoli";

/** The protocol of the model URLs. */
const Protocol = "inventor";

/** The start of each model URL. The rest is the path of the file in the folder of the SVF file. */
const ModelBase = `${Protocol}://model/`;

/** The part of the viewer's internal file service that the page uses. It is not in the public API. */
interface ViewingService {
	registerProtocolPort(protocol: string, port: MessagePort): void;
	forwardProtocolHandlerToWorker(worker: Worker): void;
}

/** The members of a viewer that the page uses. */
export interface GuiViewer {
	start(): number;
	finish(): void;
	loadModel(url: string, options: object, onSuccess: () => void, onError: (code: number, message: string) => void): void;
	addEventListener(type: string, listener: () => void): void;
	setTheme(theme: string): void;
	setBackgroundColor(red: number, green: number, blue: number, red2: number, green2: number, blue2: number): void;
}

/** The members of Autodesk.Viewing that the page uses. */
export interface Viewing {
	Initializer(options: object): Promise<void>;
	GuiViewer3D: new (container: HTMLElement, config: object) => GuiViewer;
	GEOMETRY_LOADED_EVENT: string;
	Private?: { ViewingService?: Partial<ViewingService> };
}

declare global {
	interface Window {
		Autodesk?: { Viewing?: Viewing };
	}
}

/** Reads one file of the model from the server. */
export type ReadFile = (path: string) => Promise<Uint8Array<ArrayBuffer>>;

let loaded: Promise<Viewing> | null = null;

/** Loads the viewer script and its style sheet from the Autodesk CDN, once. */
export function loadViewer(): Promise<Viewing> {
	loaded ??= new Promise<Viewing>((resolve, reject) => {
		const style = document.createElement("link");
		style.rel = "stylesheet";
		style.href = `${ViewerBase}style-v8.min.css`;
		style.integrity = StyleIntegrity;
		style.crossOrigin = "anonymous";
		document.head.appendChild(style);

		const script = document.createElement("script");
		script.src = `${ViewerBase}viewer3D-v8.min.js`;
		script.integrity = ScriptIntegrity;
		script.crossOrigin = "anonymous";
		script.onload = () => {
			const viewing = window.Autodesk?.Viewing;

			if (viewing === undefined) {
				reject(new Error("The Autodesk Viewer script loaded, but it has no Autodesk.Viewing."));
			} else {
				resolve(viewing);
			}
		};
		script.onerror = () => reject(new Error(`The Autodesk Viewer could not load from ${ViewerBase}.`));
		document.head.appendChild(script);
	});

	return loaded;
}

/** The URL of the model, for loadModel. */
export function modelUrl(entry: string): string {
	return ModelBase + entry;
}

/** The state of the connection, which lives as long as the page: the port and the Worker wrapper are made once. */
let reader: ReadFile | null = null;
let files = new Map<string, Promise<Uint8Array<ArrayBuffer>>>();
let connected = false;

/**
 * Gives the viewer its files through readFile: the viewer sends each request for an inventor:// URL to a MessagePort,
 * and the page answers with the bytes. Call it before the viewer starts. A second call (ex. after a failed start)
 * only replaces readFile, so the page registers one port and wraps Worker once.
 */
export function connectFiles(viewing: Viewing, readFile: ReadFile): void {
	reader = readFile;
	files = new Map();

	if (connected) {
		return;
	}

	const service = viewing.Private?.ViewingService;

	if (typeof service?.registerProtocolPort !== "function" || typeof service.forwardProtocolHandlerToWorker !== "function") {
		throw new Error(`Autodesk Viewer ${ViewerVersion} has no protocol port, so it cannot read files from the server.`);
	}

	const channel = new MessageChannel();

	channel.port1.onmessage = (event: MessageEvent<{ url?: unknown }>) => {
		const url = typeof event.data.url === "string" ? event.data.url : "";
		const path = url.startsWith(ModelBase) ? url.slice(ModelBase.length).split("?")[0] ?? "" : "";

		// Two workers can ask for the same file (ex. the geometry and the properties both read 0.pf), so each file is
		// read once. Each answer transfers its own copy, because a transfer empties the buffer.
		const cache = files;
		let file = cache.get(path);

		if (file === undefined) {
			const read = reader;
			file = path === "" || read === null ? Promise.reject(new Error(`The viewer asked for '${url}', which is not a model file.`)) : read(path).then(inflate(path));
			cache.set(path, file);

			// A failed read is not kept, so the next request for the file tries again.
			file.catch(() => cache.delete(path));
		}

		file.then(
			(bytes) => {
				const copy = bytes.slice();
				channel.port1.postMessage({ url, buffer: copy }, [copy.buffer]);
			},
			(error: unknown) => channel.port1.postMessage({ url, error: { message: error instanceof Error ? error.message : String(error), stack: "" } }),
		);
	};

	service.registerProtocolPort(`${Protocol}:`, channel.port2);
	forwardPortToEveryWorker(service as ViewingService);
	connected = true;
}

/**
 * The viewer gives the protocol port only to the workers that it makes for properties and 2D, not to the pool workers
 * that read the 3D geometry. So each worker that the page makes gets the port, through the viewer's own function,
 * which calls worker.doOperation. Call it once: each call wraps Worker again.
 */
function forwardPortToEveryWorker(service: ViewingService): void {
	const NativeWorker = window.Worker;

	window.Worker = class extends NativeWorker {
		constructor(url: string | URL, options?: WorkerOptions) {
			super(url, options);
			Object.assign(this, { doOperation: this.postMessage });
			service.forwardProtocolHandlerToWorker(this);
		}
	};
}

/**
 * Over HTTP the worker inflates a gzip response. Through the port the viewer inflates only .gz and .f2d files, so the
 * page inflates the other packed files (ex. .pf and .pack geometry).
 */
function inflate(path: string): (bytes: Uint8Array<ArrayBuffer>) => Promise<Uint8Array<ArrayBuffer>> {
	return async (bytes) => {
		if (bytes[0] !== 0x1f || bytes[1] !== 0x8b || /\.(gz|f2d)$/i.test(path)) {
			return bytes;
		}

		const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream("gzip"));

		return new Uint8Array(await new Response(stream).arrayBuffer());
	};
}
