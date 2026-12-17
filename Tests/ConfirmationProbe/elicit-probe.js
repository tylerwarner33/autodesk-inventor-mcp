// Minimal stdio MCP server. It tests write confirmation through elicitation or an MCP App panel, and how a settings
// problem reaches the user. See README.md in this folder. Usage: node elicit-probe.js <absolute path of the log file>
//
// With a settings problem the server keeps the write tools and asks before each write. Code words:
//   PROBE-RESULT-7   a settingsProblems line in each tool result
//   PROBE-APP-7      the banner in the confirmation panel of the write tool 'probe'
//   PROBE-NOTICE-7   the banner in the notice panel of a read tool
//   PROBE-ELICIT-7   the one-time notice through elicitation (Claude Code), at the first tool call
// Read tools:
//   probe_read           declares no UI in tools/list. Only its result carries _meta.ui.
//   probe_read_declared  declares the notice panel in tools/list, like the write tool declares the confirmation panel.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const readline = require('readline');
const { spawn } = require('child_process');

const log = process.argv[2];
const write = (line) => fs.appendFileSync(log, new Date().toISOString() + ' [' + process.pid + '] ' + line + '\n');
const send = (message) => {
	const text = JSON.stringify(message);
	write('OUT ' + (text.length > 600 ? text.slice(0, 600) + '...(' + text.length + ' chars)' : text));
	process.stdout.write(text + '\n');
};

const capabilitiesKey = 'io.modelcontextprotocol/clientCapabilities';
const uiExtension = 'io.modelcontextprotocol/ui';
const appMimeType = 'text/html;profile=mcp-app';
const confirmUri = 'ui://elicit-probe/confirm.html';
const noticeUri = 'ui://elicit-probe/notice.html';
const serverInfo = { name: 'elicit-probe', version: '3.7.0' };
const problem = "ToolSettings.json line 3: 'readonly' is not a valid value for 'tools'. The server ignores that value and asks before each write tool until you fix the file.";

// A real file with the problem, so the Open File button opens something. Line 3 holds the bad value.
const settingsPath = path.join(path.dirname(log), 'probe-settings', 'ToolSettings.json');
fs.mkdirSync(path.dirname(settingsPath), { recursive: true });
if (fs.existsSync(settingsPath) === false) {
	fs.writeFileSync(settingsPath, '// Probe copy of a local ToolSettings.json. Valid values for "tools": "all" or "read-only".\n{\n\t"tools": "readonly",\n\t"confirmWriteTools": false\n}\n');
}
const escapeHtml = (value) => value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

// The banner of both panels: the problem, how to fix it, and a button that opens the file.
const banner = (code, hidden) => `<div class="warning"${hidden ? ' id="notice" hidden' : ''}>
		<div class="warning-text"><strong>${code} Settings problem.</strong> ${problem}
			<div class="fix">File: <code>${escapeHtml(settingsPath)}</code><br>Valid values for <code>tools</code>: <code>all</code> or <code>read-only</code>. After you save the file, restart Claude.</div>
		</div>
		<button class="open-file" type="button">Open File</button>
	</div>`;

let clientCapabilities = null;
let clientName = 'unknown';
let noticeShown = false;
let nextId = 1000;
const pending = new Map();

// Desktop starts one process for the model's calls and another for the panel's calls, so a token in memory is lost.
// Each token is a file that both processes see. The first delete wins, so a token works one time only.
const tokenFolder = path.join(path.dirname(log), 'elicit-probe-tokens');
fs.mkdirSync(tokenFolder, { recursive: true });
const tokens = {
	set: (token) => fs.writeFileSync(path.join(tokenFolder, token), String(process.pid)),
	take: (token) => {
		if (/^[0-9a-f-]{36}$/.test(token) === false) return null;
		const file = path.join(tokenFolder, token);
		try {
			const issuer = fs.readFileSync(file, 'utf8');
			fs.unlinkSync(file);
			return issuer;
		} catch {
			return null;
		}
	}
};

write('PROBE START version ' + serverInfo.version);

// The host bridge that both panels share: JSON-RPC over postMessage, as the MCP Apps SDK does it.
const bridgeScript = String.raw`
	let nextId = 0;
	const pending = new Map();
	const post = (message) => window.parent.postMessage(message, '*');
	const request = (method, params) => new Promise((resolve, reject) => {
		const id = ++nextId;
		pending.set(id, { resolve, reject });
		post({ jsonrpc: '2.0', id, method, params });
	});
	const notify = (method, params) => post({ jsonrpc: '2.0', method, params });
	const report = (event, data) => request('tools/call', { name: 'probe_app_report', arguments: { event, data: JSON.stringify(data ?? null) } }).catch(() => { });
	const status = (text) => document.getElementById('status').textContent = text;
	let onToolResult = () => { };
	window.addEventListener('message', (event) => {
		const message = event.data;
		if (!message || message.jsonrpc !== '2.0') return;
		if (message.method === undefined && pending.has(message.id)) {
			const entry = pending.get(message.id);
			pending.delete(message.id);
			if (message.error) entry.reject(message.error); else entry.resolve(message.result);
		} else if (message.method === 'ui/notifications/tool-result') {
			onToolResult(message.params ?? {});
		} else if (message.method !== undefined && message.id !== undefined) {
			post({ jsonrpc: '2.0', id: message.id, result: {} });
		}
	});
	// Theme: follow the host. Its CSS variables win over the fallback palette in the style sheet.
	const applyHostContext = (context) => {
		if (!context) return;
		const root = document.documentElement;
		if (context.theme) {
			root.dataset.theme = context.theme;
			root.style.colorScheme = context.theme;
		}
		for (const [key, value] of Object.entries(context.styles?.variables ?? {})) {
			if (value) root.style.setProperty(key, value);
		}
		if (context.styles?.css?.fonts) {
			const fonts = document.createElement('style');
			fonts.textContent = context.styles.css.fonts;
			document.head.appendChild(fonts);
		}
	};
	// Open File: an app-only server tool opens the settings file in its default app. It takes no path from the panel.
	document.querySelectorAll('.open-file').forEach((button) => button.onclick = async () => {
		button.disabled = true;
		try {
			const result = await request('tools/call', { name: 'probe_open_settings', arguments: {} });
			status(result?.content?.[0]?.text ?? 'Opened.');
		} catch (error) {
			status('Could not open the file: ' + JSON.stringify(error));
		} finally {
			button.disabled = false;
		}
	});
	const systemTheme = () => window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
	document.documentElement.dataset.theme = systemTheme();
	const knownMethods = (method) => method === 'ui/notifications/host-context-changed';
	window.addEventListener('message', (event) => {
		const message = event.data;
		if (message?.jsonrpc === '2.0' && knownMethods(message.method)) {
			applyHostContext(message.params);
			report('host-context-changed', { theme: message.params?.theme ?? null });
		}
	});
	const connect = (name) => request('ui/initialize', { appInfo: { name, version: '3.3.0' }, appCapabilities: {}, protocolVersion: '2026-01-26' })
		.then((result) => {
			const context = result?.hostContext;
			applyHostContext(context);
			notify('ui/notifications/initialized', {});
			// Report the height again each time the content changes (ex. the banner text arrives with the tool result).
			const sendSize = () => notify('ui/notifications/size-changed', { width: document.documentElement.scrollWidth, height: document.documentElement.scrollHeight });
			new ResizeObserver(sendSize).observe(document.body);
			sendSize();
			report(name + ' initialized', {
				hostInfo: result?.hostInfo,
				theme: context?.theme ?? null,
				systemTheme: systemTheme(),
				variables: Object.keys(context?.styles?.variables ?? {}),
				fonts: Boolean(context?.styles?.css?.fonts),
				platform: context?.platform ?? null,
				locale: context?.locale ?? null,
				displayMode: context?.displayMode ?? null
			});
		}, (error) => status('ui/initialize failed: ' + JSON.stringify(error)));
`;

// An optional icon file next to the log replaces the letter badge: elicit-probe-icon.svg (inline) or .png (data URI).
const iconFolder = path.dirname(log);
let iconHtml = '<span class="badge">I</span>';
let iconSource = 'letter badge';
const svgIcon = path.join(iconFolder, 'elicit-probe-icon.svg');
const pngIcon = path.join(iconFolder, 'elicit-probe-icon.png');
if (fs.existsSync(svgIcon)) {
	// Keep only the <svg> element. A script or an event attribute in the file is removed, because the panel runs it.
	const svg = fs.readFileSync(svgIcon, 'utf8').match(/<svg[\s\S]*<\/svg>/i)?.[0] ?? '';
	const clean = svg.replace(/<script[\s\S]*?<\/script>/gi, '').replace(/\son\w+\s*=\s*("[^"]*"|'[^']*')/gi, '');
	iconHtml = '<span class="icon">' + clean + '</span>';
	iconSource = svgIcon;
} else if (fs.existsSync(pngIcon)) {
	iconHtml = '<img class="icon" alt="" src="data:image/png;base64,' + fs.readFileSync(pngIcon).toString('base64') + '">';
	iconSource = pngIcon;
}
write('ICON ' + iconSource);

// The fallback palette follows the theme. Each color first takes the host's variable, when the host sends one.
// The accent is the Autodesk blue, so the panel reads as part of the Inventor tools inside Claude's own look.
const style = String.raw`
	:root[data-theme="light"] {
		--fb-bg: #ffffff; --fb-bg-2: #f5f5f5; --fb-text: #1f1f1f; --fb-text-2: #5f5f5f; --fb-border: #d9d9d9;
		--fb-hover-border: #a6a6a6;
		--fb-warn-bg: #fff4e0; --fb-warn-border: #e8a33d; --fb-accent: #0696d7; --fb-accent-hover: #0a7fb8; --fb-accent-text: #ffffff;
	}
	:root[data-theme="dark"] {
		--fb-bg: #262626; --fb-bg-2: #303030; --fb-text: #ececec; --fb-text-2: #a8a8a8; --fb-border: #4a4a4a;
		--fb-hover-border: #6f6f6f;
		--fb-warn-bg: #3d3220; --fb-warn-border: #e8a33d; --fb-accent: #0696d7; --fb-accent-hover: #38abe0; --fb-accent-text: #ffffff;
	}
	body {
		margin: 0; padding: 12px 14px; font-size: 14px; line-height: 1.45;
		font-family: var(--font-sans, system-ui, "Segoe UI", sans-serif);
		background: var(--color-background-primary, var(--fb-bg));
		color: var(--color-text-primary, var(--fb-text));
	}
	.header { display: flex; align-items: center; gap: 8px; font-size: 12px; font-weight: 600; letter-spacing: 0.02em;
		color: var(--color-text-secondary, var(--fb-text-2)); margin-bottom: 10px; }
	/* The letter tile: the Inventor yellow, and Artifakt Element, which Autodesk products install on the machine. */
	/* 17px and weight 900 center the letter within 0.1px (measured in Edge at 8x). */
	.badge { width: 18px; height: 18px; border-radius: 3px; background: #dbae03; color: #222222; flex: none;
		display: inline-flex; align-items: center; justify-content: center;
		font-family: "Artifakt Element", "Segoe UI", sans-serif; font-size: 17px; font-weight: 900; line-height: 1; }
	.icon { width: 18px; height: 18px; display: inline-flex; }
	.icon svg { width: 100%; height: 100%; }
	.warning { border-left: 3px solid var(--color-border-warning, var(--fb-warn-border)); background: var(--color-background-warning, var(--fb-warn-bg));
		border-radius: 0 6px 6px 0; padding: 8px 10px; margin-bottom: 10px; }
	.warning { display: flex; align-items: center; gap: 12px; }
	.warning[hidden] { display: none; }
	.warning-text { flex: 1; min-width: 0; }
	.fix { margin-top: 4px; font-size: 13px; color: var(--color-text-secondary, var(--fb-text-2)); overflow-wrap: anywhere; }
	.open-file { margin-right: 0; white-space: nowrap; flex: none; }
	.question { margin: 10px 0 12px; }
	code { font-family: var(--font-mono, ui-monospace, Consolas, monospace); font-size: 0.92em; padding: 1px 4px; border-radius: 4px;
		background: var(--color-background-secondary, var(--fb-bg-2)); }
	button { font: inherit; padding: 6px 18px; margin-right: 8px; cursor: pointer; border-radius: 6px;
		border: 1px solid var(--color-border-primary, var(--fb-border)); background: var(--color-background-secondary, var(--fb-bg-2));
		color: var(--color-text-primary, var(--fb-text)); }
	button.primary { background: var(--fb-accent); border-color: var(--fb-accent); color: var(--fb-accent-text); }
	/* Hover mixes 10% of the text color into the button's own background, so it shows with any host colors. */
	button:hover:not(:disabled) {
		background: color-mix(in srgb, var(--color-text-primary, var(--fb-text)) 10%, var(--color-background-secondary, var(--fb-bg-2)));
		border-color: var(--fb-hover-border); }
	button.primary:hover:not(:disabled) { background: var(--fb-accent-hover); border-color: var(--fb-accent-hover); }
	button:disabled { opacity: 0.45; cursor: default; }
	#status { margin-top: 10px; font-size: 13px; color: var(--color-text-secondary, var(--fb-text-2)); }
`;

const confirmHtml = String.raw`<!DOCTYPE html>
<html lang="en">
<head><meta charset="UTF-8"><style>${style}</style></head>
<body>
	<div class="header">${iconHtml}Inventor MCP · Confirm a change</div>
	${banner('PROBE-APP-7', false)}
	<div class="question">The model wants to call <code>probe</code> (a simulated write tool). Allow this call?</div>
	<button id="allow" class="primary" disabled>Allow</button><button id="decline" disabled>Decline</button>
	<div id="status">Connecting to the host...</div>
<script>
${bridgeScript}
	let token = null;
	onToolResult = (result) => {
		token = result._meta?.['probe/token'] ?? null;
		report('confirm tool-result', { hasToken: token !== null });
		document.getElementById('allow').disabled = false;
		document.getElementById('decline').disabled = false;
		status(token ? 'Waiting for your answer.' : 'Waiting for your answer. (No token in the result _meta.)');
	};
	async function answer(choice) {
		document.getElementById('allow').disabled = true;
		document.getElementById('decline').disabled = true;
		status('Sending ' + choice + '...');
		try {
			const result = await request('tools/call', { name: 'probe_confirm', arguments: { token: token ?? 'no-token', answer: choice } });
			status(result?.content?.[0]?.text ?? JSON.stringify(result));
		} catch (error) {
			status('The call failed: ' + JSON.stringify(error));
			report('confirm-failed', error);
		}
	}
	document.getElementById('allow').onclick = () => answer('allow');
	document.getElementById('decline').onclick = () => answer('decline');
	connect('elicit-probe-confirm');
</script>
</body>
</html>`;

const noticeHtml = String.raw`<!DOCTYPE html>
<html lang="en">
<head><meta charset="UTF-8"><style>${style}</style></head>
<body>
	<div class="header">${iconHtml}Inventor MCP · Settings</div>
	${banner('PROBE-NOTICE-7', true)}
	<div id="status">Connecting to the host...</div>
<script>
${bridgeScript}
	onToolResult = (result) => {
		const notice = result._meta?.['probe/notice'] ?? null;
		report('notice tool-result', { hasNotice: notice !== null });
		if (notice) {
			document.getElementById('notice').hidden = false;
			status('The read ran. Writes ask first until the file is fixed.');
		} else {
			status('No settings problems.');
		}
	};
	connect('elicit-probe-notice');
</script>
</body>
</html>`;

const tools = [
	{
		name: 'probe',
		description: 'Probe: a simulated write tool that needs the user to confirm it. It asks through elicitation, or shows a confirmation panel.',
		inputSchema: { type: 'object', properties: {} },
		_meta: { ui: { resourceUri: confirmUri, visibility: ['model', 'app'] } }
	},
	{
		name: 'probe_read',
		description: 'Probe: a simulated read tool. It declares no panel.',
		inputSchema: { type: 'object', properties: {} }
	},
	{
		name: 'probe_read_declared',
		description: 'Probe: a simulated read tool that declares a notice panel.',
		inputSchema: { type: 'object', properties: {} },
		_meta: { ui: { resourceUri: noticeUri, visibility: ['model', 'app'] } }
	},
	{
		name: 'probe_confirm',
		description: 'Probe: the confirmation panel calls this with the user\'s answer. Only the panel may call it.',
		inputSchema: { type: 'object', properties: { token: { type: 'string' }, answer: { type: 'string', enum: ['allow', 'decline'] } }, required: ['token', 'answer'] },
		_meta: { ui: { resourceUri: confirmUri, visibility: ['app'] } }
	},
	{
		name: 'probe_open_settings',
		description: 'Probe: a panel opens the settings file in its default app. Only a panel may call it.',
		inputSchema: { type: 'object', properties: {} },
		_meta: { ui: { resourceUri: confirmUri, visibility: ['app'] } }
	},
	{
		name: 'probe_app_report',
		description: 'Probe: a panel reports what the host gave it. Only a panel may call it.',
		inputSchema: { type: 'object', properties: { event: { type: 'string' }, data: { type: 'string' } }, required: ['event'] },
		_meta: { ui: { resourceUri: confirmUri, visibility: ['app'] } }
	}
];

const result = (id, value) => send({ jsonrpc: '2.0', id, result: value });
const text = (value) => ({ content: [{ type: 'text', text: value }] });
const problemLine = { type: 'text', text: 'settingsProblems: PROBE-RESULT-7 ' + problem };

// Sends one elicitation and resolves with the answer, or with null after 60 seconds.
function elicit(message) {
	return new Promise((resolve) => {
		const id = nextId++;
		const timer = setTimeout(() => {
			pending.delete(id);
			write('ELICIT TIMEOUT');
			resolve(null);
		}, 60000);
		pending.set(id, { resolve, timer });
		send({ jsonrpc: '2.0', id, method: 'elicitation/create', params: { message, requestedSchema: { type: 'object', properties: {} } } });
		write('ELICIT SENT ' + message.slice(0, 60));
	});
}

async function callTool(message) {
	const name = message.params?.name;
	const args = message.params?.arguments ?? {};
	write('CALL ' + name + ' from client ' + clientName + ' ' + JSON.stringify(args));
	if (name === 'probe_open_settings') {
		// The path is fixed on the server. The panel cannot choose which file opens.
		const child = spawn('explorer.exe', [settingsPath], { detached: true, stdio: 'ignore' });
		child.on('error', (error) => write('OPEN FAILED ' + error.message));
		child.unref();
		write('OPEN SETTINGS ' + settingsPath);
		return text('Opened ToolSettings.json in its default app. After you save it, restart Claude.');
	}
	if (name === 'probe_app_report') {
		write('APP REPORT ' + args.event + ' ' + args.data);
		return text('Logged.');
	}
	if (name === 'probe_confirm') {
		const issuer = tokens.take(args.token);
		const valid = issuer !== null;
		write('CONFIRM answer ' + args.answer + ', token ' + (valid ? 'valid, issued by process ' + issuer : 'NOT valid (' + args.token + ')'));
		return text(!valid ? 'Refused: the token is not valid. The panel must answer for a call of this session.'
			: args.answer === 'allow' ? 'Allowed. The simulated write ran.' : 'Declined. The simulated write did not run.');
	}

	const callCapabilities = message.params?._meta?.[capabilitiesKey];
	const capabilities = callCapabilities ?? clientCapabilities;
	const canElicit = Boolean(capabilities?.elicitation);

	// The one-time notice, before the first tool call runs. Only a client that can ask shows it.
	if (canElicit && noticeShown === false) {
		noticeShown = true;
		const answer = await elicit('PROBE-ELICIT-7 Inventor MCP settings problem: ' + problem + ' Continue?');
		write('NOTICE ANSWER ' + JSON.stringify(answer));
		if (answer?.action !== 'accept') {
			return text('The user did not accept the settings notice (' + (answer?.action ?? 'no answer') + '). The call did not run. ' + problemLine.text);
		}
	}

	if (name === 'probe_read' || name === 'probe_read_declared') {
		write('READ ' + name + (name === 'probe_read' ? ', the result alone carries _meta.ui' : ', the tool declares _meta.ui'));
		return {
			content: [{ type: 'text', text: 'The simulated read ran.' }, problemLine],
			_meta: { ui: { resourceUri: noticeUri }, 'probe/notice': problem }
		};
	}

	if (name === 'probe') {
		if (canElicit) {
			const answer = await elicit('Probe: allow this call? Settings problem: ' + problem);
			write('ELICIT ANSWER ' + JSON.stringify(answer));
			return { content: [{ type: 'text', text: 'Elicitation answer: ' + JSON.stringify(answer) }, problemLine] };
		}
		// The token goes only in _meta, where the panel reads it.
		const token = crypto.randomUUID();
		tokens.set(token);
		write('PANEL RESULT sent, token ' + token);
		return {
			content: [
				{ type: 'text', text: 'The client cannot ask through elicitation. A confirmation panel is shown to the user. The write runs only after the user clicks Allow in the panel.' },
				problemLine
			],
			_meta: { ui: { resourceUri: confirmUri }, 'probe/token': token }
		};
	}

	return null;
}

const rl = readline.createInterface({ input: process.stdin });
rl.on('line', (line) => {
	if (!line.trim()) return;
	write('IN  ' + line);
	const message = JSON.parse(line);

	if (message.method === 'server/discover') {
		write('DISCOVER received');
		result(message.id, { supportedVersions: ['2025-11-25'], capabilities: { tools: {}, resources: {} }, serverInfo });
	} else if (message.method === 'initialize') {
		clientCapabilities = message.params.capabilities;
		clientName = message.params.clientInfo?.name ?? 'unknown';
		write('CLIENT ' + JSON.stringify(message.params.clientInfo) + ' offered ' + message.params.protocolVersion);
		write('CAPABILITIES ' + JSON.stringify(clientCapabilities));
		result(message.id, {
			protocolVersion: message.params.protocolVersion,
			capabilities: { tools: {}, resources: {}, extensions: { [uiExtension]: {} } },
			serverInfo
		});
	} else if (message.method === 'tools/list') {
		result(message.id, { tools });
	} else if (message.method === 'resources/list') {
		result(message.id, { resources: [
			{ uri: confirmUri, name: 'Probe confirmation panel', mimeType: appMimeType },
			{ uri: noticeUri, name: 'Probe notice panel', mimeType: appMimeType }
		] });
	} else if (message.method === 'resources/templates/list') {
		result(message.id, { resourceTemplates: [] });
	} else if (message.method === 'resources/read') {
		const uri = message.params?.uri;
		write('RESOURCE READ ' + uri);
		const html = uri === confirmUri ? confirmHtml : uri === noticeUri ? noticeHtml : null;
		if (html === null) {
			send({ jsonrpc: '2.0', id: message.id, error: { code: -32002, message: 'Resource not found' } });
			return;
		}
		result(message.id, { contents: [{ uri, mimeType: appMimeType, text: html, _meta: { ui: { prefersBorder: true, csp: { connectDomains: [], resourceDomains: ['data:'] } } } }] });
	} else if (message.method === 'tools/call') {
		callTool(message).then((value) => {
			if (value === null) {
				send({ jsonrpc: '2.0', id: message.id, error: { code: -32602, message: 'Unknown tool ' + message.params?.name } });
			} else {
				result(message.id, value);
			}
		}, (error) => {
			write('CALL FAILED ' + error.stack);
			send({ jsonrpc: '2.0', id: message.id, error: { code: -32603, message: String(error) } });
		});
	} else if (message.id !== undefined && message.method === undefined && pending.has(message.id)) {
		const entry = pending.get(message.id);
		clearTimeout(entry.timer);
		pending.delete(message.id);
		entry.resolve(message.result ?? { error: message.error });
	} else if (message.method && message.id !== undefined) {
		write('UNHANDLED REQUEST ' + message.method);
		send({ jsonrpc: '2.0', id: message.id, error: { code: -32601, message: 'Method not found' } });
	} else if (message.method) {
		write('NOTIFICATION ' + message.method);
	}
});

rl.on('close', () => write('STDIN CLOSED (client disconnected)'));
process.on('exit', (code) => write('PROBE EXIT code ' + code));
