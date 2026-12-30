// The MCP App panel of the TylerWarner Inventor MCP server: the confirmation of a write tool, the start question of
// inventor_start, and the notice of a settings problem.
// All data comes from the tool result and goes into the page through textContent, never as HTML.
// The keys and the tool names must match McpTools/ConfirmationPanel.cs in the server.

import {
	App,
	applyDocumentTheme,
	applyHostFonts,
	applyHostStyleVariables,
	type McpUiHostContext,
	type McpUiToolResultNotification,
} from "@modelcontextprotocol/ext-apps";

type ToolResult = McpUiToolResultNotification["params"];

/** The call that waits for the user's answer, from the result `_meta` of the write call. */
interface Confirmation {
	token: string;
	/** The digest of the call that the panel shows. The server runs the call only when the digest is the same. */
	digest: string;
	tool: string;
	title: string | null;
	arguments: string;
	canAlwaysAllow: boolean;
	/** "write" asks about the tool. "unsaved-changes" asks about a document with unsaved changes of the user. */
	kind: "write" | "unsaved-changes";
	document: string | null;
	/** True when the call ends an Inventor that does not respond, by force. */
	endsByForce: boolean;
	/** True when the answer runs no call: the model calls the tool again, in the process that started the Inventor. */
	runsAgain: boolean;
	/** True when the call closes documents and throws away their unsaved changes. */
	discardsUnsavedChanges: boolean;
	/** The Inventor process, when the server asks to end it because the call of this panel hangs. Else null. */
	notResponding: number | null;
}

/** The start question, from the result `_meta` of inventor_start when the user's start mode is "ask". */
interface StartChoice {
	token: string;
	digest: string;
	/** False when a variable of the client entry sets the mode, so a saved choice would not apply. */
	canRemember: boolean;
}

/** The settings problems, from the result `_meta` of any call while a problem exists. */
interface SettingsNotice {
	problems: string[];
	file: string;
	canOpenFile: boolean;
	policy: boolean;
}

const ConfirmationKey = "inventormcp/confirmation";
const AlwaysAllowKey = "inventormcp/always-allow";
const SettingsKey = "inventormcp/settings";
const ConfirmTool = "inventor_confirm";
const OpenSettingsTool = "inventor_open_settings";
const StartChoiceKey = "inventormcp/start-choice";
const StartSavedKey = "inventormcp/start-saved";
const ChooseStartTool = "inventor_choose_start";
const QuestionStateTool = "inventor_question_state";
const QuestionStateKey = "inventormcp/question-state";
const NotRespondingKey = "inventormcp/not-responding";

/**
 * How long the panel waits for a confirmed call. The library stops after 60 s, but a write can work longer, and the
 * server needs 2 minutes to find that Inventor hangs.
 */
const ConfirmedCallTimeout = 60 * 60 * 1000;

/** How often a panel that shows again asks if the confirmed call ended. */
const RunningCheckInterval = 3000;

/** The most characters of a result that go to the context of the model. */
const ModelContextLimit = 2000;

function element<T extends HTMLElement>(id: string): T {
	const found = document.getElementById(id);

	if (found === null) {
		throw new Error(`The panel has no element '${id}'.`);
	}

	return found as T;
}

const page = {
	title: element("title"),
	settings: element("settings"),
	settingsEffect: element("settings-effect"),
	problems: element<HTMLUListElement>("problems"),
	fix: element("fix"),
	openFile: element<HTMLButtonElement>("open-file"),
	confirm: element("confirm"),
	tool: element("tool"),
	toolTitle: element("tool-title"),
	questionWrite: element("question-write"),
	questionEnd: element("question-end"),
	endProcess: element("end-process"),
	argumentsLabel: element("arguments-label"),
	questionUnsaved: element("question-unsaved"),
	document: element("document"),
	unsavedTool: element("unsaved-tool"),
	discardsUnsaved: element("discards-unsaved"),
	arguments: element("arguments"),
	allow: element<HTMLButtonElement>("allow"),
	alwaysAllow: element<HTMLButtonElement>("always-allow"),
	deny: element<HTMLButtonElement>("deny"),
	denyLabel: element("deny-label"),
	result: element("result"),
	start: element("start"),
	remember: element<HTMLInputElement>("remember"),
	rememberLabel: element("remember-label"),
	startVisible: element<HTMLButtonElement>("start-visible"),
	startHidden: element<HTMLButtonElement>("start-hidden"),
	startCancel: element<HTMLButtonElement>("start-cancel"),
	status: element("status"),
};

const showStatus = (text: string): void => {
	page.status.textContent = text;
};

const isRecord = (value: unknown): value is Record<string, unknown> => typeof value === "object" && value !== null;

function readConfirmation(value: unknown): Confirmation | null {
	if (isRecord(value) === false || typeof value.token !== "string" || typeof value.digest !== "string" || typeof value.tool !== "string") {
		return null;
	}

	return {
		token: value.token,
		digest: value.digest,
		tool: value.tool,
		title: typeof value.title === "string" ? value.title : null,
		arguments: typeof value.arguments === "string" ? value.arguments : "{}",
		canAlwaysAllow: value.canAlwaysAllow === true,
		kind: value.kind === "unsaved-changes" ? "unsaved-changes" : "write",
		document: typeof value.document === "string" ? value.document : null,
		endsByForce: value.endsByForce === true,
		runsAgain: value.runsAgain === true,
		discardsUnsavedChanges: value.discardsUnsavedChanges === true,
		notResponding: typeof value.notResponding === "number" ? value.notResponding : null,
	};
}

function readStartChoice(value: unknown): StartChoice | null {
	if (isRecord(value) === false || typeof value.token !== "string" || typeof value.digest !== "string") {
		return null;
	}

	return { token: value.token, digest: value.digest, canRemember: value.canRemember === true };
}

function readSettings(value: unknown): SettingsNotice | null {
	if (isRecord(value) === false || Array.isArray(value.problems) === false) {
		return null;
	}

	const problems = value.problems.filter((problem): problem is string => typeof problem === "string");

	return problems.length === 0
		? null
		: {
			problems,
			file: typeof value.file === "string" ? value.file : "",
			canOpenFile: value.canOpenFile === true,
			policy: value.policy === true,
		};
}

function firstText(result: ToolResult): string {
	for (const block of result.content ?? []) {
		if (block.type === "text") {
			return block.text;
		}
	}

	return "";
}

function errorText(error: unknown): string {
	return error instanceof Error ? error.message : JSON.stringify(error);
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
}

function showSettings(settings: SettingsNotice): void {
	page.settings.hidden = false;

	page.settingsEffect.textContent = settings.policy
		? "The server offers only the read-only tools and asks before each write."
		: "The server ignores the wrong values and asks before each write tool until you fix them.";

	page.problems.replaceChildren(...settings.problems.map((problem) => {
		const item = document.createElement("li");
		item.textContent = problem;
		return item;
	}));

	page.fix.textContent = settings.policy
		? "Only your IT department can change a policy. Contact your IT department."
		: settings.canOpenFile
			? `File: ${settings.file}. After you save the file, restart Claude.`
			: "Correct the variable in the client entry of the server, then restart Claude.";

	page.openFile.hidden = settings.canOpenFile === false;
}

function showConfirmation(confirmation: Confirmation): void {
	const unsaved = confirmation.kind === "unsaved-changes";

	token = confirmation.token;
	digest = confirmation.digest;
	toolName = confirmation.tool;
	toolTitle = confirmation.title;
	kind = confirmation.kind;
	hungProcess = confirmation.notResponding;
	endsByForce = confirmation.endsByForce;
	runsAgain = confirmation.runsAgain;
	page.title.textContent = unsaved
		? "TylerWarner Inventor MCP · Your unsaved changes"
		: endsByForce ? "TylerWarner Inventor MCP · Inventor does not respond" : "TylerWarner Inventor MCP · Confirm a change";
	page.confirm.hidden = false;
	page.questionWrite.hidden = unsaved || endsByForce;
	page.questionEnd.hidden = endsByForce === false;
	page.allow.textContent = endsByForce ? "End Inventor" : "Allow Once";
	page.denyLabel.textContent = endsByForce ? "Keep It" : "Deny";
	page.deny.title = `${page.denyLabel.textContent} (Esc)`;
	page.questionUnsaved.hidden = unsaved === false;
	page.tool.textContent = confirmation.tool;
	page.toolTitle.textContent = confirmation.title === null ? "" : ` (${confirmation.title})`;
	page.document.textContent = confirmation.document ?? "The document";
	page.unsavedTool.textContent = confirmation.tool;
	page.alwaysAllow.title = unsaved
		? "Do not ask again before a call changes a document with your unsaved changes, for each tool."
		: `Do not ask again before ${confirmation.tool}.`;
	page.discardsUnsaved.hidden = confirmation.discardsUnsavedChanges === false;
	page.endProcess.textContent = hungProcess === null ? "" : ` (process ${hungProcess})`;
	// The model did not make this call, and the question names the process.
	page.argumentsLabel.hidden = hungProcess !== null;
	page.arguments.hidden = hungProcess !== null;
	showArguments(confirmation.arguments);
	page.alwaysAllow.hidden = confirmation.canAlwaysAllow === false;
	setConfirmButtons(true);
	showStatus(hungProcess === null
		? "Nothing changes until you answer."
		: "Your call was not canceled, so it can still finish. Nothing is ended until you answer.");
}

const app = new App({ name: "inventor-mcp-panel", version: "1.0.0" });

let token: string | null = null;
let digest = "";
let toolName = "";
let toolTitle: string | null = null;
let kind: Confirmation["kind"] = "write";
let endsByForce = false;
let runsAgain = false;
let hungProcess: number | null = null;

type Answer = "allow" | "always-allow" | "deny";

/** True after the user answers in this panel, so a late state of the question does not replace the status. */
let answeredHere = false;

/** The answer that the server recorded. Null when it has none: the question expired, or the record is gone. */
interface ClosedQuestion {
	answer: string | null;
	saved: boolean;
	/** How long the confirmed call runs. Null when it does not run. */
	runningSeconds: number | null;
	/** True when the server knows that the confirmed call ended. False after a restart of the server. */
	ended: boolean;
	failed: boolean;
	/** The Inventor process that did not respond to the call, or null. */
	notResponding: number | null;
	/** The question that the call led to, or null. */
	nextQuestion: Confirmation | null;
}

/**
 * Asks the server if the question was closed before. The host builds the panel again from the first result when the
 * user comes back to the chat, so the result alone always looks like an open question.
 *
 * @returns The closed question, or null when the user can still answer, or when the server gives no state.
 */
async function readClosedQuestion(questionToken: string): Promise<ClosedQuestion | null> {
	try {
		const result = await app.callServerTool({ name: QuestionStateTool, arguments: { token: questionToken } });
		const state = result._meta?.[QuestionStateKey];

		if (result.isError === true || isRecord(state) === false || state.waiting !== false || answeredHere) {
			return null;
		}

		return {
			answer: typeof state.answer === "string" ? state.answer : null,
			saved: state.saved === true,
			runningSeconds: typeof state.runningSeconds === "number" ? state.runningSeconds : null,
			ended: state.ended === true,
			failed: state.failed === true,
			notResponding: typeof state.notResponding === "number" ? state.notResponding : null,
			nextQuestion: readConfirmation(state.nextQuestion),
		};
	} catch {
		// The buttons stay on. The server refuses an answer to a closed question.
		return null;
	}
}

/**
 * Asks the server for the right to tell Claude how the call ended. The host can build the panel again while the call
 * runs, so two pages can know the end, and only one of them must send the message.
 *
 * @param otherwise The result when the server knows no such call (ex. it refused the answer), or gives no answer.
 */
async function claimMessage(questionToken: string, otherwise: boolean): Promise<boolean> {
	try {
		const result = await app.callServerTool({ name: QuestionStateTool, arguments: { token: questionToken, claimMessage: true } });
		const state = result._meta?.[QuestionStateKey];

		return isRecord(state) && state.ended === true ? state.messageClaimed === true : otherwise;
	} catch {
		return otherwise;
	}
}

/** Shows that the call runs, with the time after 10 s, so a long call does not look like a click that did nothing. */
function showRunning(seconds: number): void {
	const shown = Math.floor(seconds / 10) * 10;
	const what = hungProcess === null ? "Running the call..." : "Ending Inventor...";
	showStatus(shown === 0 ? what : hungProcess === null ? `${what} ${shown} s. Inventor did not answer yet.` : `${what} ${shown} s.`);
}

const wait = (milliseconds: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, milliseconds));

/** Shows the earlier answer to a write call, with the buttons off. */
async function closeAnsweredConfirmation(questionToken: string): Promise<void> {
	let closed = await readClosedQuestion(questionToken);

	if (closed === null) {
		return;
	}

	setConfirmButtons(false);

	while (closed.runningSeconds !== null) {
		showRunning(closed.runningSeconds);
		await wait(RunningCheckInterval);
		const next = await readClosedQuestion(questionToken);

		// The server is gone, so nothing more comes about this call.
		closed = next ?? { ...closed, runningSeconds: null };
	}

	// The page that sent the answer is gone, so this page asks the next question.
	if (closed.nextQuestion !== null) {
		showConfirmation(closed.nextQuestion);
		await closeAnsweredConfirmation(closed.nextQuestion.token);
		return;
	}

	// The page that sent the answer is gone, so this page tells Claude.
	if (closed.ended && (closed.answer === "allow" || closed.answer === "always-allow") && await claimMessage(questionToken, false)) {
		const meta: Record<string, unknown> = { [AlwaysAllowKey]: { saved: closed.saved } };

		if (closed.notResponding !== null) {
			meta[NotRespondingKey] = closed.notResponding;
		}

		await tellClaude(closed.answer, closed.failed, meta);
		return;
	}

	if (closed.notResponding !== null) {
		showStatus("Inventor did not respond to this call. Tell Claude to wait, or to end Inventor.");
		return;
	}

	const savedText = closed.saved ? " Always Allow was saved." : "";

	switch (closed.answer) {
		case "deny":
			showStatus(endsByForce ? "You chose Keep It. This question ended nothing." : "You denied this call. It did not run.");
			break;
		case "allow":
			showStatus(`You answered ${endsByForce ? "End Inventor" : "Allow Once to this call"}. Ask Claude for the result.`);
			break;
		case "always-allow":
			showStatus(`You answered Always Allow to this call.${savedText} Ask Claude for the result.`);
			break;
		case "second-question":
			showStatus(`You allowed this call, and it then asked about your unsaved changes.${savedText} If you did not answer that question, ask Claude to make the change again.`);
			break;
		default:
			showStatus("This question is closed: it was answered before, or it expired. If you still want the change, ask Claude to make it again.");
	}
}

/** Shows the earlier answer to the start question, with the buttons off. */
async function closeAnsweredStart(questionToken: string): Promise<void> {
	const closed = await readClosedQuestion(questionToken);

	if (closed === null) {
		return;
	}

	setStartButtons(false);
	page.remember.checked = closed.saved;

	const savedText = closed.saved ? " Your choice was saved." : "";

	switch (closed.answer) {
		case "visible":
			showStatus(`You chose Show It.${savedText}`);
			break;
		case "hidden":
			showStatus(`You chose Hidden.${savedText}`);
			break;
		case "cancel":
			showStatus("You chose Don't Start. This question started nothing.");
			break;
		default:
			showStatus("This question is closed: it was answered before, or it expired. To start Inventor, ask Claude again.");
	}
}

function setConfirmButtons(enabled: boolean): void {
	page.allow.disabled = enabled === false;
	page.alwaysAllow.disabled = enabled === false;
	page.deny.disabled = enabled === false;
}

/**
 * The status after the answer, with the result of "Always Allow" when the user chose it.
 * Always Allow is saved before the call runs, so a call that fails can still have saved it.
 */
function doneText(choice: Answer, failed: boolean, meta: Record<string, unknown>): string {
	if (choice === "deny") {
		return failed ? "The call did not run, or it failed. Tell Claude." : hungProcess !== null
			? "Nothing was ended. Your call can still finish."
			: endsByForce ? "Nothing was ended." : "Denied. Nothing was changed.";
	}

	if (meta[NotRespondingKey] !== undefined) {
		return "Inventor does not respond. The call was not canceled, so it can still change the model. Tell Claude to wait, or to end Inventor.";
	}

	const first = hungProcess !== null
		? failed ? "Inventor was not ended." : "Inventor was ended. Its unsaved changes are lost."
		: failed ? "The call did not run, or it failed." : runsAgain ? "Allowed. Claude must call the tool again to run it." : "Done.";
	const next = failed ? "Tell Claude." : "Tell Claude to continue.";

	if (choice !== "always-allow") {
		return `${first} ${next}`;
	}

	const saved = meta[AlwaysAllowKey];
	const what = kind === "unsaved-changes" ? "a call changes a document with your unsaved changes" : toolName;

	if (isRecord(saved) && saved.saved === true) {
		return `${first} Always Allow was saved: TylerWarner Inventor MCP no longer asks before ${what}. ${next}`;
	}

	// No answer about Always Allow: the server refused the answer before it saved anything.
	return isRecord(saved)
		? `${first} Always Allow was not saved: ${typeof saved.message === "string" ? saved.message : "no reason from the server."} ${next}`
		: `${first} Always Allow was not saved. ${next}`;
}

/**
 * The result as indented JSON when it is JSON, else as it came. A snippet result has its return value as a JSON
 * string inside the JSON, so that string is indented too.
 */
function formatResult(text: string): string {
	let parsed: unknown;

	try {
		parsed = JSON.parse(text);
	} catch {
		return text;
	}

	if (isRecord(parsed) && typeof parsed.returnValue === "string") {
		try {
			const value: unknown = JSON.parse(parsed.returnValue);

			if (typeof value === "object" && value !== null) {
				parsed = { ...parsed, returnValue: value };
			}
		} catch {
			// A plain text return value stays as it is.
		}
	}

	return JSON.stringify(parsed, null, 2);
}

/** Invisible characters, and characters that change the order of text, as the server escapes them (ToolPipeline.Visible). */
const HiddenCharacter = /[\p{Cf}\p{Zl}\p{Zp}\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F-\u009F]/u;

/** Adds the text to the element, with each hidden character as a marked \uXXXX, so it cannot hide or reorder text. */
function appendVisible(target: HTMLElement, text: string): void {
	let plain = "";

	for (const character of text) {
		if (HiddenCharacter.test(character) === false) {
			plain += character;
			continue;
		}

		target.append(plain);
		plain = "";

		const mark = document.createElement("span");
		mark.className = "hidden-character";
		mark.title = "An invisible character, or one that changes the order of text";
		mark.textContent = `\\u${(character.codePointAt(0) ?? 0).toString(16).toUpperCase().padStart(4, "0")}`;
		target.append(mark);
	}

	target.append(plain);
}

/**
 * Shows each argument in its own box: a text value as the text itself (ex. code with its line breaks), and any other
 * value as JSON. Text in a value cannot look like another argument, because each value has its own box.
 * Arguments that are not a JSON object show as they came.
 */
function showArguments(json: string): void {
	let parsed: unknown;

	try {
		parsed = JSON.parse(json);
	} catch {
		parsed = undefined;
	}

	const boxes: HTMLElement[] = [];

	if (isRecord(parsed) && Array.isArray(parsed) === false) {
		for (const [name, value] of Object.entries(parsed)) {
			const label = document.createElement("div");
			label.className = "argument-name";
			appendVisible(label, name);

			const box = document.createElement("pre");
			appendVisible(box, typeof value === "string" ? value : JSON.stringify(value, null, 2));

			boxes.push(label, collapsible(box));
		}
	}

	if (boxes.length === 0) {
		const box = document.createElement("pre");
		appendVisible(box, json);
		boxes.push(collapsible(box));
	}

	page.arguments.replaceChildren(...boxes);
}

/**
 * Puts a box in a wrapper with a Show all / Collapse button. The collapsed box shows 5 lines and scrolls, so all of
 * the text is still in it. The button shows only when the text does not fit, which a ResizeObserver checks when the
 * box first shows and when its width changes the line wraps.
 */
function collapsible(box: HTMLElement): HTMLElement {
	const lines = (box.textContent ?? "").split("\n").length;
	const expandText = `Show all (${lines} ${lines === 1 ? "line" : "lines"})`;
	const toggle = document.createElement("button");
	toggle.type = "button";
	toggle.className = "toggle";
	toggle.textContent = expandText;
	toggle.hidden = true;
	box.classList.add("collapsed");

	toggle.addEventListener("click", () => {
		const collapsed = box.classList.toggle("collapsed");
		toggle.textContent = collapsed ? expandText : "Collapse";
	});

	new ResizeObserver(() => {
		if (box.classList.contains("collapsed")) {
			toggle.hidden = box.scrollHeight <= box.clientHeight + 1;
		}
	}).observe(box);

	const wrapper = document.createElement("div");
	wrapper.className = "box";
	wrapper.append(box, toggle);
	return wrapper;
}

/**
 * Sends a message to the chat that starts the next turn of the model, so the user does not have to tell Claude to
 * continue. The message shows as the user's own, so it is fixed text from the panel, and never the result: a result
 * can hold text from Inventor or a file, which must stay data and never become an instruction of the user. The
 * result goes only to the model context. The tool title comes from the server. A document name does not go in, for the
 * same reason as the result.
 * The answer and the tool are first, because the host shows this text to the user for approval. The text has no
 * Markdown, because the host shows it as plain text.
 *
 * @param hung The Inventor process that did not respond, or null.
 * @returns True when the host took the message.
 */
async function continueChat(choice: Answer, failed: boolean, saved: boolean, hung: number | null): Promise<boolean> {
	if (app.getHostCapabilities()?.message === undefined) {
		return false;
	}

	const label = endsByForce ? (choice === "deny" ? "Chose Keep It" : "Chose End Inventor") : choice === "deny" ? "Denied" : choice === "allow" ? "Allowed once" : saved ? "Always allowed" : "Allowed once (Always Allow was not saved)";
	const title = toolTitle === null ? "" : ` (${toolTitle})`;
	const unsaved = kind === "unsaved-changes" ? ", on a document with my unsaved changes" : "";

	// A host can accept the model context and not give it to the model, so the text does not say that the model has the result.
	// See .agents/rules/mcp-clients.md, "Panels in Claude Desktop chat".
	const where = "Check the result with a read tool.";

	// A refused Deny can be for a call that ran before (ex. an old panel after a restart), so it does not say that nothing changed.
	const next = hung !== null
		? `Inventor (process ${hung}) does not respond, and the call was not canceled. Do not retry. Ask me if I want to wait. Only if I choose to end it, call inventor_stop with processId ${hung} and endNotResponding.`
		: choice === "deny"
		? failed
			? `The server did not accept this answer. ${where}`
			: endsByForce
				? hungProcess !== null
					? `Inventor (process ${hungProcess}) does not respond to the call that I allowed before. Nothing was ended, and the call was not canceled. I want to wait. Do not retry, and do not end Inventor another way.`
					: "Nothing was ended. Do not end Inventor another way."
				: "Nothing changed. Continue without this change, and do not make it another way."
		: runsAgain && failed === false
			? `Nothing ran yet. Call ${toolName} again with the same arguments to run it.`
		: hungProcess !== null
			? failed
				? `Inventor (process ${hungProcess}) did not respond to the call that I allowed before. I clicked End Inventor, but the server did not end it. Read the state with inventor_session.`
				: `Inventor (process ${hungProcess}) did not respond to the call that I allowed before. I clicked End Inventor, and the server ended it. That call did not finish, and unsaved changes are lost. This session uses no Inventor now, and there is nothing to end.`
		: `${failed ? "The call failed or did not run." : "The call ran."} ${where} Continue.`;

	try {
		const sent = await app.sendMessage({
			role: "user",
			content: [{ type: "text", text: `${label}: ${toolName}${title}${unsaved}.\n${next}` }],
		});

		return sent.isError !== true;
	} catch {
		// The host refused the message. The status still tells the user to tell Claude.
		return false;
	}
}

/**
 * Shows how the call ended, and sends the message to the chat. The host can answer before the user allows its own prompt
 * for the message, so the status does not say that Claude continues.
 */
async function tellClaude(choice: Answer, failed: boolean, meta: Record<string, unknown>): Promise<void> {
	const saved = meta[AlwaysAllowKey];
	const hung = meta[NotRespondingKey];
	const done = doneText(choice, failed, meta);
	showStatus(done);

	if (await continueChat(choice, failed, isRecord(saved) && saved.saved === true, typeof hung === "number" ? hung : null)) {
		showStatus(done.replace(
			/ Tell Claude( to continue)?\.$/,
			" A message with your answer goes to Claude, so it continues. If you decline that message, tell Claude to continue."));
	}
}

/** Shows a result in a box that shows 5 lines until the user clicks Show all. */
function showResult(shown: string): void {
	const box = document.createElement("pre");
	box.textContent = shown;
	page.result.replaceChildren(collapsible(box));
}

async function answer(choice: Answer): Promise<void> {
	if (token === null) {
		return;
	}

	const answeredToken = token;
	const started = Date.now();
	answeredHere = true;
	setConfirmButtons(false);

	if (choice === "deny") {
		showStatus("Sending your answer...");
	} else {
		showRunning(0);
	}

	const progress = choice === "deny" ? undefined : setInterval(() => showRunning((Date.now() - started) / 1000), 10000);

	try {
		const result = await app.callServerTool({ name: ConfirmTool, arguments: { token, digest, answer: choice } }, { timeout: ConfirmedCallTimeout });
		clearInterval(progress);
		const text = firstText(result);
		const next = readConfirmation(result._meta?.[ConfirmationKey]);

		// The call found unsaved changes that the user made, or it hangs, so the server asks a second question.
		if (next !== null) {
			showConfirmation(next);

			if (next.kind === "unsaved-changes") {
				showStatus("Nothing changed yet. The document has unsaved changes that you made. Answer again.");
			}

			return;
		}

		const failed = result.isError === true;
		showStatus(doneText(choice, failed, result._meta ?? {}));

		// The status line says all that the result of an accepted Deny says.
		if (text !== "" && ((choice !== "deny" && runsAgain === false && hungProcess === null) || failed)) {
			page.result.hidden = false;
			showResult(formatResult(text));
		}

		// The model does not see a panel. A host that supports it adds this to the context of the model.
		await app.updateModelContext({
			content: [{ type: "text", text: `The user answered ${choice} in the confirmation panel. Result: ${text.slice(0, ModelContextLimit)}` }],
		}).catch(() => {
			// The host has no model context. The message to the chat tells the model to check the result.
		});

		// A deny runs no call, so there is nothing to claim.
		if (choice === "deny" || await claimMessage(answeredToken, true)) {
			await tellClaude(choice, failed, result._meta ?? {});
		}
	} catch (error) {
		showStatus(`The answer could not be sent: ${errorText(error)}`);
	} finally {
		clearInterval(progress);
	}
}

let startChoice: StartChoice | null = null;

type StartAnswer = "visible" | "hidden" | "cancel";

function showStartChoice(choice: StartChoice): void {
	startChoice = choice;
	page.title.textContent = "TylerWarner Inventor MCP · Start Inventor";
	page.start.hidden = false;
	page.rememberLabel.hidden = choice.canRemember === false;
	page.remember.checked = false;
	setStartButtons(true);
	showStatus("Nothing starts until you answer.");
}

function setStartButtons(enabled: boolean): void {
	page.startVisible.disabled = enabled === false;
	page.startHidden.disabled = enabled === false;
	page.startCancel.disabled = enabled === false;
	page.remember.disabled = enabled === false;
}

/**
 * Sends the choice to the chat, so the model calls inventor_start again with it. The panel does not start Inventor:
 * Claude Desktop sends the calls of a panel to a second server process, and the process that starts Inventor owns it.
 * The text is fixed, as in continueChat.
 */
async function continueStart(choice: StartAnswer, saved: boolean): Promise<boolean> {
	if (app.getHostCapabilities()?.message === undefined) {
		return false;
	}

	const text = choice === "cancel"
		? "Canceled: inventor_start (Start Inventor).\nNothing was started. Do not start Inventor another way."
		: `Chose ${choice === "hidden" ? "Hidden" : "Show It"}: inventor_start (Start Inventor).\nCall inventor_start again with hidden ${choice === "hidden" ? "true" : "false"}.${saved ? " The choice is saved for the next starts." : ""}`;

	try {
		const sent = await app.sendMessage({ role: "user", content: [{ type: "text", text }] });
		return sent.isError !== true;
	} catch {
		// The host refused the message. The status still tells the user to tell Claude.
		return false;
	}
}

async function answerStart(choice: StartAnswer): Promise<void> {
	if (startChoice === null) {
		return;
	}

	const remember = choice !== "cancel" && page.remember.checked;
	answeredHere = true;
	setStartButtons(false);
	showStatus("Sending your answer...");

	try {
		const result = await app.callServerTool({
			name: ChooseStartTool,
			arguments: { token: startChoice.token, digest: startChoice.digest, answer: choice, remember },
		});

		if (result.isError === true) {
			showStatus(`The answer was not accepted. ${formatMessage(firstText(result))}`);
			return;
		}

		const saved = result._meta?.[StartSavedKey] === true;
		const what = choice === "cancel" ? "Inventor does not start." : `Inventor starts ${choice === "hidden" ? "hidden" : "with its window"}.`;
		const savedText = remember ? (saved ? " Your choice is saved." : " Your choice was not saved.") : "";
		showStatus(`${what}${savedText} Tell Claude to continue.`);

		void app.updateModelContext({
			content: [{ type: "text", text: `The user answered ${choice} in the start panel of inventor_start.` }],
		}).catch(() => undefined);

		if (await continueStart(choice, saved)) {
			showStatus(`${what}${savedText} A message with your answer goes to Claude, so it continues. If you decline that message, tell Claude to continue.`);
		}
	} catch (error) {
		setStartButtons(true);
		showStatus(`The answer could not be sent: ${errorText(error)}`);
	}
}

/** The message of a JSON result, else the text as it came. */
function formatMessage(text: string): string {
	try {
		const parsed: unknown = JSON.parse(text);

		if (isRecord(parsed) && typeof parsed.message === "string") {
			return parsed.message;
		}
	} catch {
		// Not JSON, so the text shows as it came.
	}

	return text;
}

page.startVisible.addEventListener("click", () => void answerStart("visible"));
page.startHidden.addEventListener("click", () => void answerStart("hidden"));
page.startCancel.addEventListener("click", () => void answerStart("cancel"));

page.allow.addEventListener("click", () => void answer("allow"));
page.alwaysAllow.addEventListener("click", () => void answer("always-allow"));
page.deny.addEventListener("click", () => void answer("deny"));

// Esc denies, as in the prompts of the host. No key allows a call: a key pressed by mistake must never change a model.
// In the start question, Esc starts nothing.
document.addEventListener("keydown", (event) => {
	if (event.key !== "Escape") {
		return;
	}

	if (page.deny.disabled === false && page.deny.offsetParent !== null) {
		event.preventDefault();
		void answer("deny");
	} else if (page.startCancel.disabled === false && page.startCancel.offsetParent !== null) {
		event.preventDefault();
		void answerStart("cancel");
	}
});

// The server opens only its own settings file. The panel sends no path.
page.openFile.addEventListener("click", () => void (async () => {
	page.openFile.disabled = true;

	try {
		const result = await app.callServerTool({ name: OpenSettingsTool, arguments: {} });
		showStatus(firstText(result) || "Opened.");
	} catch (error) {
		showStatus(`The file could not be opened: ${errorText(error)}`);
	} finally {
		page.openFile.disabled = false;
	}
})());

// The handlers are set before connect, because the host can send the result as soon as the handshake ends.
app.ontoolresult = (result) => {
	const meta: Record<string, unknown> = result._meta ?? {};
	const settings = readSettings(meta[SettingsKey]);
	const confirmation = readConfirmation(meta[ConfirmationKey]);

	if (settings !== null) {
		showSettings(settings);
	}

	if (confirmation !== null) {
		showConfirmation(confirmation);
		void closeAnsweredConfirmation(confirmation.token);
		return;
	}

	const start = readStartChoice(meta[StartChoiceKey]);

	if (start !== null) {
		showStartChoice(start);
		void closeAnsweredStart(start.token);
		return;
	}

	if (settings !== null) {
		page.title.textContent = "TylerWarner Inventor MCP · Settings";
		showStatus("The call ran. Fix the settings to stop this notice.");
		return;
	}

	// A call that asked nothing (ex. a start that the setting decided, or a tool that Always Allow lets run).
	showStatus(formatMessage(firstText(result)) || "The call ran with no question.");
};

app.onhostcontextchanged = (context) => applyHostContext(context);

applyDocumentTheme(window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");

// autoResize (on by default) reports the height each time the content changes, so the host shows no scroll bar.
app.connect()
	.then(() => {
		applyHostContext(app.getHostContext());
		showStatus("Waiting for the call...");
	})
	.catch((error: unknown) => showStatus(`The panel could not connect to the host: ${errorText(error)}`));
