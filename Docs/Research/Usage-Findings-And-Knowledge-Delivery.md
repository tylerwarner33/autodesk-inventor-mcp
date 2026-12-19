# Usage Findings and Knowledge Delivery

Status: **research.** Real usage of the server found traps, missing tools and knowledge that does not reach the
clients. This document records the findings, where each one should go, and how the Skills over MCP extension fits.
The work that came from it is done. The checks of how the skills reach a client are in "Checks of the skill delivery"
below. Only the removal of `inventor_skill` is left, which waits for the clients to support the extension.

## Source of the findings

- Inventor tool calls in Claude Code sessions, in three repositories: this repository, a project that edits an iLogic
	template library, and a plugin project that uses the plugin loop.
- `%LOCALAPPDATA%\InventorMcp\executed-code.log`. Many snippets are the server's own (from `inventor_run_plugin` and
	`inventor_drawing_layout`). The rest were written by a model, most of them short. Most snippets ran with no target
	document, because the snippet opens its own files.
- `server-*.log` and `addin.log`.
- The plugin project's own loop document, which was found accurate.

### MCP clients

Most requests came from Claude Code, some from Visual Studio, and a few from Claude Desktop (chat and agent mode).

## What the usage shows

1. **`inventor_eval_csharp` gets almost all the traffic.** `inventor_run_plugin`, `inventor_drawing_layout` and
	`inventor_api_lookup` follow. The dedicated read tools (ex. `inventor_parameters`, `inventor_health`,
	`inventor_assembly_tree`) are almost never used. `inventor_parameters` already reports values in document units,
	but models converted by hand instead. So a better `inventor_eval_csharp` helps more than more text.

2. **A small share of calls failed, and the same traps came back.** Models seldom called `inventor_api_lookup`, and
	usually only after a compile failed.

3. **Knowledge in `.agents/rules/` does not reach the users of the server.** The `get_Rules(Document)` trap is
	documented in `inventor-interop.md`, but that file loads only for agents that work on this repository.
	The sessions in the template library project hit the trap again.

4. **General Inventor facts were learned in one project, and stay there.** Examples: the `.ipj` library path lock,
	file version forward compatibility, and the style library override. A session in another project cannot find
	them.

5. **iLogic triggers were the largest time cost.** The templates have a top level rule that lists many parameters
	as triggers, so each parameter change runs the full rule chain again. The longest calls were each several minutes:
	a `RunRule` of the top level rule, and a loop that copied user parameters into a copy, where each `Expression`
	write ran the rule chain again. A single parameter write took seconds. `RulesOnEventsEnabled = false` did not
	help. `RulesEnabled = false` did: a write then took milliseconds.

### Durations from the server logs

Most `inventor_eval_csharp` calls finish well under a second, but a few iLogic calls ran for minutes.
`inventor_run_plugin` takes 10 to 45 s for each case. `inventor_drawing_layout` and `inventor_api_lookup` finish in
about a second. No timeout fired. The "about 10 s" rule is not followed in practice for iLogic work. Some calls went to
the client's background, and one of them waited in the queue behind another Claude Code session's work on the same
Inventor. `inventor_start` took up to about 90 s.

What worked: snippets with their own `Stopwatch` guard that stopped a loop after some seconds.

### Failure classes

| Class | Example |
| --- | --- |
| Wrong member or type name (compile), the most common | CS1061 on `Balloon.RangeBox`, `GeneralDimension.RangeBox`, `DimensionStyle.ExtensionLineGap`, `PartFeatures.CutFeatures`, `PartsListStyle.HeadingTextStyle`, `LeaderStyle.TextStyle`, `WorkPoint.Suppressed`, `Parameter.Driven`, `AllLeafOccurrences` on the definition; CS0117 on `kWorkFeatureCenterline`; CS0234 on `Microsoft.VisualBasic` |
| Cast or type (compile) | CS0019 `object / double` from `Parameter.Value`; CS0266 `MateConstraint` to `AssemblyConstraint`; `Style.Copy` returns `Style`; CS1002 on a top level `using var` |
| iLogic through `dynamic` | `auto.Rules(doc)`; `get_Rules` or `GetRule` with a `PartDocument` argument; CS1061 on `object` when the automation object is not `dynamic` |
| COM `E_FAIL` | Writes to a document that is not modifiable; `((Document)o.Definition.Document).FullFileName` on some occurrences; `XDirectionEntity` on a suppressed pattern; closing a referenced part before its parent |
| COM `E_INVALIDARG` | Boolean `AddByExpression`; Content Center part through `Occurrences.Add`; unknown model state name in `AddWithOptions`; `Documents.Add` with a template that is open |
| `NullReference`, `TargetInvocation`, `ArgumentOutOfRange` | Mostly on suppressed occurrences or features |
| `inventor-not-running` | Inventor closed between turns |
| No active document | `inventor_run_ilogic`, `inventor_orientation` |
| `unsaved-changes` refusal | Opening a generated drawing marks it dirty, so the next call was refused until `allowUnsavedChanges` was passed |
| Plugin signature mismatch | "No 'Run' overload matches" |
| Globals cast across load contexts | During add-in development |
| Call blocked by a modal dialog | iLogic "Security Alert" after a rule edit through the API |
| Output over the token limit | `inventor_assembly_tree` at depth 3, and one snippet |
| Noise in a successful result | CS8632 nullable warnings |
| Main thread warning (over 20 s) | Some on plugin runs that cannot be split |

Many pairs of consecutive snippets in `executed-code.log` are near copies. Many are a fix and a resend:

- `HolePlacementDefinition` to `SketchHolePlacementDefinition`
- `GeneralDimension` to `LinearGeneralDimension`
- a `PlanarFace` cast to `Face` and `(Plane)face.Geometry`
- `face.RangeBox` to `face.Evaluator.RangeBox`
- `Parameter.Value` to `(double)p.Value`
- `auto.Rules(doc)` to `auto.get_Rules(doc)`
- `d.Style` through `InvokeMember` after `dynamic` failed
- `Documents.Open` swapped with `ItemByName` again and again, because the model did not know whether the file was open

The rest are the same snippet sent again for each case folder, which is a batching pattern.

### Other log facts

- `addin.log` has no exceptions, HRESULTs or handler failures, because handler failures are not written there.
- Most of its lines were `Pipe accept failed: All pipe instances are busy`, written in a few minutes during the test
	with more than four connections, before the fix.
- Two bridge starts have no `Bridge stopping` line, so Inventor terminated. One is the Win32Exception 1816 crash in
	`inventor-interop.md`.
- Some `The bridge connection dropped. Reconnecting once` warnings (`IOException`, "Pipe is broken"). Each came after
	an Inventor restart, and each reconnected.
- No `inventor-busy` result was seen.

## Findings, by where they should go

### 1. Tool changes

These have the highest value, because they work for every model. Text does not reach a model that never calls the
tool (see the Visual Studio GPT-5.3-Codex result in `Docs/Research/Architecture-Evidence.md`, "The modeling rules
travel in the initialize response").

Ordered by value.

1. **`inventor_eval_csharp` helpers in the script globals.** The recurring idioms in the model snippets:
	- `Documents.Open` (mostly invisible), `ItemByName`, `FullFileName` loops, `Close` and `CloseAll(false)`. Add a
		helper that opens a document by path, or reuses the open copy, and remembers whether the snippet opened it. The
		`documentName` input of the tools works only for documents that are already open.
	- The iLogic add-in GUID written out, `get_Rules` or `GetRule`, `RunRule`, and rule `Text` edits. Add an iLogic
		helper that takes any document type and does the `(Document)` cast.
	- A manual `/ 2.54` far more often than `ConvertUnits`. Add `In(cm)`, `Mm(cm)` and their inverses.
	- Existence checks for user parameters (`try { ups[n] } catch`). Add a `TryGet` helper.
	- `StringBuilder`, `try`/`catch`, `Stopwatch` and `dynamic` in many snippets. A small output and time guard helper
		would shorten every snippet.
	- Optionally, a way to reference a project's assemblies from a snippet. Today a model must build a scratch
		entry point and call it through `inventor_run_plugin` to call project code.
2. **Better errors from `inventor_eval_csharp`.**
	- On CS1061, add the `inventor_api_lookup` near matches for that type to the diagnostics.
	- On `E_FAIL` from a write, check `IsModifiable`, and report the active `.ipj` and its library paths. In one
		session it took several calls to find that every `Expression` write failed because of the project.
	- After a failed snippet, list the documents it created. Failed snippets left a new unsaved assembly open.
	- Remove CS8632 nullable warnings from the diagnostics of a successful result.
3. **iLogic tools.**
	- `inventor_ilogic_rules`: list the rules of a document (name, active flag, length).
	- `inventor_ilogic_rule_get`: read one rule, or write all rules to files.
	- `inventor_ilogic_rule_set`: insert or replace at an anchor that must occur exactly once. It handles CRLF,
		keeps a backup of the old text and returns a diff. Rule text was often dumped and compared by hand.
	- Let `inventor_run_ilogic` take a document path, and run a named rule with a timeout. It failed with no active
		document, so the model stopped using it.
	- A `suppressRules` option on `inventor_set_parameter`, `inventor_eval_csharp` and a bulk parameter write. It
		sets `iLogicAutomation.RulesEnabled = false` for the batch and restores it in `finally`.
4. **`inventor_session` reports more state.**
	- The active `.ipj`, its workspace and its library paths (`DesignProjectManager` was often read by hand).
	- `IsModifiable` for each open document (often checked by hand).
	- Whether a modal dialog is open, so a blocked call can be explained.
5. **`inventor_parameters`.** Add an `add_or_update` option, so a model does not have to check that a user
	parameter exists first.
6. **Feature and geometry tools.** Snippets often filtered health by hand, walked occurrences, read
	`PatternElements` transforms, scanned cylindrical faces to prove that holes exist, and read `RangeBox`.
	- `inventor_features`: name, type, suppressed flag, health and, for a pattern, the count and spacing
		expressions, the direction entity and the parent features.
	- `inventor_pattern_elements`: the transform of each element.
	- A geometry check that counts holes by radius and gives their positions, to verify a cut.
7. **`inventor_run_plugin`.**
	- Return the log lines that carry a warning or error marker, with a cap. Today it returns only the count and the
		tail, so the model ran many separate greps on the log. Optionally accept a `logPattern`, because the model
		often wanted other lines of the plugin's own log too.
	- Do not add the main thread warning to a plugin run. A run cannot be split, and runs with a large export take
		long.
	- Report the time a call waited in the queue. Parallel calls ran one after the other, and the last result came
		minutes later.
	- Consider a `cases[]` batch mode.
8. **`inventor_drawing_layout`.**
	- Add checks for arrowhead to arrowhead spacing, arrowhead to another leader, and a leader tip that lands on a
		component other than the one its balloon names. On one case it reported 0 issues, but the user found ambiguous
		balloons, with arrowheads too close together and one on another component. The model had to render the PDF to
		find this.
	- Report the union of annotation extents for each view, and the gaps between view groups. The model measured a
		spacing rule by hand in many snippets.
	- Report the time to open the drawing. The first result took much longer on the wall clock than
		`elapsedMilliseconds` showed. A drawing that was already open returned fast.
9. **`inventor_health`.** Leave out features that are suppressed on purpose, or add `includeSuppressed`. One part
	listed many.
10. **`inventor_assembly_tree`.** Add a summary mode or paging, and optionally iProperties and constraint health.
	It was seldom called, and one call went over the token limit.
11. **The `unsaved-changes` guard.** Opening a generated drawing marks it dirty, so the guard refused the next call.
	Either document this, or do not count a document that is dirty only from an open or an update.
12. **New tools.**
	- `inventor_close_documents(under)`: close the documents under a folder in the correct order, with the close
		order of `inventor_run_plugin`. `Documents.CloseAll` was called again and again in one session. It closes the
		user's documents too, and it still left hidden case documents open. Later that session had hundreds of the
		user's documents open with one assembly dirty. The model correctly asked the user before it closed anything.
	- A batch file information reader: iProperties per model state, last saved version (Design Tracking pid 67),
		model state names, work point and iMate names, for many paths with no need to keep them open. Paged snippets
		did this by hand, and the model also read the saved version outside Inventor with a Python library.
	- `inventor_styles`, with a diff of two documents. A reflection dump for this wrote thousands of lines per file.
	- A test copy tool: copy a document tree with a new prefix and repoint its references. This was done by hand
		with `File.Copy`, clearing the read-only attribute, and `ReplaceReference`.
	- A sheet to image export, so a drawing can be checked visually with no PDF renderer outside Inventor. A Python
		PDF library was used for this many times.
13. **Logging.**
	- Record the outcome and the duration of each snippet in `executed-code.log`. Today it has only the time, the
		tool and the document, not the calling client.
	- `SafeAsync` returns errors as normal payloads, so every server log line says `IsError = false` and the logs
		cannot count failures. Log the error code of the result.
	- `retainedFileCountLimit: 7` counts one file per process. With many clients, most days were already deleted.
		Retain by day, not by file.
	- Write handler failures to `addin.log`.

### 2. Server instruction additions

`ServerInstructions.md` reaches every client, in every session, so keep it to the traps that happen often.
Visual Studio asks the user to trust the server again each time this text changes, so make the changes in one
release, not one at a time.

Proposed lines:

- Changing a parameter can run iLogic rules again (ex. a top level rule that lists many parameters as triggers). To
	batch writes, set `iLogicAutomation.RulesEnabled = false`, restore it in `finally`, then run the rule once.
	`RulesOnEventsEnabled` does not stop parameter change runs.
- A write that fails with `E_FAIL` usually means the document is not modifiable. Check `IsModifiable` and the
	active project: a file under an `.ipj` library path is read-only by design.
- Close only the documents you opened. Never call `Documents.CloseAll`.
- Before `Save` or `SaveAs`, compare the file's saved version with the Inventor version that will read it next.
	A file saved in a newer release, even a newer point release, does not open in an older one. In one session a
	template was saved in a newer point release with no check, and it could no longer be used by the older
	release that reads it.
- Never answer a question dialog on the user's behalf, ex. an iLogic Security Alert. The server closes an
	information dialog that has only `OK`, and gives its text in the result. See
	`Docs/Research/Blocking-Dialog-Detection.md`, "Decision: close information dialogs, default on".
	`DialogSettings.json` sets the answer to each dialog type (`Docs/Dialog-Settings.md`).
- Calls run one at a time on Inventor's main thread. A slow call can be another client's work.
- `Parameter.Value` and some definition members (ex. `RectangularPatternFeatureDefinition.XCount`) are typed as
	`object`. Cast them (ex. `((Parameter)d.XCount).Expression`).
- Use one time limit. Today the instructions say about 10 s and the server warning says 20 s.

### 3. On-demand guide content

This is longer material that a model needs only for some tasks. Each topic loads only when it applies, like the
`.agents/rules/` pattern, but for the users of the server. See "The Skills over MCP extension" for how to serve it.

- **interop**: the content of `inventor-interop.md` that applies to snippets, plus:
	- `AddMateConstraint` returns `MateConstraint`. Use `var` or a cast.
	- `AssemblyComponentDefinition` does not convert implicitly to `ComponentDefinition`.
	- `Style.Copy` returns the base `Style`. Cast it (ex. to `TextStyle`).
	- The iLogic `get_Rules` and `GetRule` argument must be statically typed `Inventor.Document`, and the automation
		object must be `dynamic`.
	- Read an occurrence's file with `ReferencedDocumentDescriptor.FullDocumentName`, not through
		`Definition.Document`, which can give `E_FAIL`. Guard suppressed occurrences and suppressed patterns.
	- `ReplaceReference` is on `DocumentDescriptor.ReferencedFileDescriptor`.
	- `CompositeiMateDefinition` has `Count` and an indexer, not an `iMateDefinitions` collection.
	- `SubOccurrences` has no `ItemByName`.
	- A boolean user parameter needs `AddByValue(name, true, kBooleanUnits)`. `AddByExpression` gives `E_INVALIDARG`.
	- `DrawingDimension.Style` is not on the base interface. Cast to the specific type (ex. `LinearGeneralDimension`).
	- `PartsListStyle` uses `ColumnHeaderTextStyle`.
	- A face range box is `face.Evaluator.RangeBox`. A planar face's plane is `(Plane)face.Geometry`.
	- A top level `using var` does not compile in a snippet (CS1002).
	- Close a parent before the parts it references. Closing a referenced part first gives `E_FAIL`.
	- `Documents.Add` with a template that is open gives `E_INVALIDARG`. So does `AddWithOptions` with a model state
		name that does not exist. Read the names first with `FileManager.GetModelStates`.
- **ilogic**:
	- Parameter change triggers, their cost, and batching with `RulesEnabled`.
	- A rule without `Sub Main` cannot declare functions. In a rule with `Sub Main`, insert code inside it.
	- Editing rule text through the API can make iLogic block the rule with a Security Alert on the next run.
		The call then waits until the user clicks.
	- Opening an assembly can run on-open rules: a call can report `E_FAIL` while the file opened and became dirty.
		Check `inventor_documents` before a retry.
	- A rule can raise a modal dialog in a partial test setup, which blocks Inventor.
- **projects-and-files**:
	- The `.ipj` library path lock. The Vault read-only flag and the library path are two separate layers, and
		clearing one leaves the same error. A sibling editing project with only a workspace path is the usual way
		to edit library files.
	- Forward compatibility of saved versions, and how to read the saved version (pid 67, `SoftwareVersionSaved`).
		Files at or below the reader's build open. Files above it do not, even across point releases.
	- A "Data Format Has Changed" dialog migrates the file when you click OK. Click Cancel for a file that an older
		release must read.
	- A Content Center part does not insert by file path (`Occurrences.Add` gives `E_INVALIDARG`,
		`AddByComponentDefinition` gives `E_FAIL`). Use the Content Center API.
	- `MemberEditScope` is stored in each file, not in the session. A factory write with `kEditAllMembers`
		overwrote the Part Number of every member in one part.
	- A file with only `[Primary]` has `IsModelStateMember` false and no `FactoryDocument`.
	- Writes to a member document are allowed, and `SaveAs` on an assembly also saves the changed member parts.
	- A STEP file wraps long `PRODUCT(...)` lines. A regular expression over the text must allow new lines.
	- An add-in DLL that Inventor has loaded is locked, so a full build fails with MSB3061 on the copy step while
		Inventor runs. That is not a compile failure. Build to another `OutDir`, or build the other projects only.
- **drawings**:
	- A read-only style library replaces a template's layer styles at `Documents.Add`, so template edits may not
		reach the output, and a host with no active project gives different results. A probe showed that a change to
		a template's local text style did survive `Documents.Add`, so the override is not the same for every style.
	- `DrawingView.Position` moves the view and carries its balloons and dimension text. A rescale after
		annotation strands them. Fit once, before annotation.
	- There is no OLE object API. An OLE table in a template cannot be read or deleted.
	- `DrawingCurve` has no visible or hidden flag.
	- The API cannot export a `.styxml` file. Only the Styles Editor can.
- **modeling**: the content of `inventor-modeling.md`, plus:
	- Dimension sketch geometry from a projected work plane, not from a body vertex or a face edge. It stays stable
		when the geometry changes. (A user correction.)
	- Base a pattern direction on a work axis, not on a feature edge. If the feature that owns the edge is
		suppressed, the pattern fails with it.
	- A flush constraint with an offset can solve on either side. Test mate against flush and the sign of the offset,
		then check the resulting position.

### 4. Workflows

These are procedures of several steps that worked well. Each one is a candidate for a skill (see below).

- **Safe template edit.** Make test copies with a prefix, so references do not resolve to the masters. Clear the
	read-only attribute and repoint the references. Take a baseline measurement. Test with `StartTransaction` and
	`Abort`. Change one parameter per call. Validate at several input values. Then change the masters, and open them
	visibly for the user's review and check-in. Never check files in or out of Vault for the user.
- **iLogic rule edit.** Back up the rule text, use anchors that must match exactly once, stop if they do not,
	compare the text before and after, then run the rule once with triggers off.
- **Plugin loop cycle.** Edit, build the project the loop loads, check the build time stamp, one
	`inventor_run_plugin` per case, `inventor_drawing_layout` on every case, then a visual check of the output. There
	were no client timeouts and no stale DLL runs. `Docs/Plugin-Development-Loop.md` already has most of this.
- **Read back after a failed write.** Read the state before a retry, because a failed call can still change the
	model.
- **Split long work.** One parameter per call, a `Stopwatch` guard in each loop, and paging with `Skip` and `Take`
	when a read covers many files.
- **Probe project code.** `inventor_eval_csharp` cannot reference a project's assemblies, so build a scratch entry
	point and call it through `inventor_run_plugin`.

### 5. Documentation cleanups in this repository

- `AGENTS.md` points to `Docs/Tasks/` for outstanding work. Until this document, that folder was empty.

### 6. Ideas raised before and not built

From earlier sessions in this repository:

- A server side check after every write (`Docs/Architecture.md`). Not built, because current models call
	`inventor_health`. The GPT-5.3-Codex result is a reason to look at it again.
- Versioned pipe aliases for releases side by side.
- Compressing the API XML in the package.
- `.github/copilot-instructions.md` (set aside).
- A shared team feed and a release pipeline (not now). A team feed is also the route by which the skills below
	reach other team members.
- A signature check before `inventor_run_plugin` runs, which named binding made unnecessary.
- The open items in `Docs/Tasks/Live-Verification.md`.
- A question in an earlier session: whether `inventor_session` is "a slash command or a skill with dynamic
	loading". That is the gap that skills over MCP fill.

### Not for this repository

A client project's own details stay in that project's repository: its `.ipj` names, its rule names and parameter
conventions, its deployment settings, the defects in its CAD content, and the status of its jobs and bugs.

## Repository conventions that shape the answer

- Knowledge a model needs to use the tools travels with the server, in `ServerInstructions.md`, and must reach
	every client. It was tested from outside this repository.
- Rules that cost context in every session stay out of it. They load on demand (`AGENTS.md` and `.agents/rules/`,
	which are tool neutral and not in the automatically loaded `.claude/rules/`).
- `Docs/` is for permanent documentation. `Docs/Research/` keeps the evidence that tasks and decisions come from.
	`Docs/Tasks/` is for action items and is deleted when done.
- Code remarks say what a change needs, plus a pointer. Measurements and history go in `Docs/` or the rules.
- Nothing specific to one client project goes in this repository.
- Paths use variables such as `%LOCALAPPDATA%`, not a user's own path.
- Client configuration is one machine wide entry per client, not a file per repository.

## Current server surface

The surface when this research was done:

- The tools, in `Source/InventorMcp.Server/McpTools/` (`InventorTool.cs` holds `SafeAsync` and the 20 s warning).
- **No MCP prompts and no MCP resources.** `Program.cs` registers only `WithStdioServerTransport()` and
	`WithToolsFromAssembly()`.
- `ServerInstructions.md` is an embedded resource. `Program.cs` reads it at start and sends it as
	`ServerInstructions` in the `initialize` response.
- `ModelContextProtocol` 2.0.0, which already serves base protocol `2026-07-28` requests (see the
	`inventor_start` section of `Docs/Architecture.md`).

## The Skills over MCP extension

### What it is

[Skills over MCP](https://github.com/modelcontextprotocol/ext-skills) (`io.modelcontextprotocol/skills`,
SEP-2640, final) lets a server publish skills in the [Agent Skills](https://agentskills.io) format. The source of
truth is `specification/stable/skills.mdx` in that repository.

- **Format.** A skill is a directory with a `SKILL.md` that starts with `name` and `description` frontmatter, plus
	any supporting files. The extension is only a transport binding: the file format belongs to the Agent Skills
	specification. So content written in that format today does not need a rewrite later. Only the way it is served
	changes.
- **Addresses.** Each file is a resource at `skill://<skill-path>/<file-path>`. The last segment of the skill path
	must equal `name` (ex. `skill://inventor/drawings/SKILL.md` for a skill named `drawings`).
- **Discovery.** The server declares the extension in its capabilities and must declare `resources`.
	`skills/list` returns each skill's frontmatter and a manifest of its files, each with a SHA-256 digest and a
	size. `skills/get` returns one skill. Both carry `ttlMs` and `cacheScope`. An empty list does not prove that
	there are no skills.
- **Dynamic skills.** A skill can give `"resources": "dynamic"` in place of a manifest, for content made at run
	time. It then has no integrity check, and a client may refuse to load it.
- **Limits.** At most 512 files and 16 MiB per skill.
- **Directories.** A server that declares `directoryRead: true` must answer `resources/directory/read` for every
	skill directory.
- **Progressive loading.** The client reads the list only. It reads `SKILL.md` when the skill is activated, and
	each supporting file only when it is needed. Reading `SKILL.md` alone does not activate a skill. The client
	verifies each file against the manifest and the frontmatter against the entry, and does not use content that
	does not match.
- **Nested skills.** A skill directory can hold nested skills. They are supporting content, and each needs its own
	approval.
- **Base protocol.** `2026-07-28` or later.
- **Security, for the client.**
	- Treat the content as untrusted, as with any text from a server.
	- Get the user's approval per skill, and bind that approval to the file digests. A change to the files revokes
		it.
	- Show which server the skill came from, and keep names separate per server, so a server cannot shadow another
		skill.
	- Ignore frontmatter that widens permissions (ex. `allowed-tools`) unless the user approves it.
	- Keep cached skill content out of the folders where the client finds local skills.
	- A digest proves the content did not change. It does not prove the content is safe, because the same server
		supplies both.

Servers that implement it: Hugging Face `hf-mcp-server` (TypeScript), `github-stars-contrib-mcp-server` (Python)
and a `github-mcp-server` prototype (Go).

### How it overlaps with the findings

| Finding | Covered by the extension? |
| --- | --- |
| 1. Tool changes | **No.** A skill is text. It cannot add a helper to `inventor_eval_csharp`, return log lines, or detect a dialog. |
| 2. Server instruction additions | **No.** The extension does not replace server instructions. Traps that apply to every call must still be in the text that every client gets at start. |
| 3. On-demand guide content | **Yes, directly.** This is what the extension is for: a list of short descriptions at start, and the full text only when the task needs it. Each topic above becomes a skill, ex. `skill://inventor/drawings/SKILL.md`. |
| 4. Workflows | **Yes.** A workflow is a skill whose `SKILL.md` names the tools to call in order. |
| Knowledge for other team members | **Yes.** The skills travel in the server package from the feed, so a team member gets them with the tools, with nothing to install per client. The digest pinning means the content cannot change without a new approval. |
| The `.agents/rules/` pattern | **The same idea.** The rule frontmatter (`name`, `description`, `triggers`) is close to the Agent Skills frontmatter. The difference is the audience: `.agents/rules/` is for agents that work on this repository, and served skills are for agents that use the server. |

The extension also replaces two ideas that came up before it was found: MCP prompts for the workflows, and an
`inventor_guide(topic)` tool for the guide content. The skill format gives both of them a standard shape.

### Why it cannot be the only path yet

- **No client of this server supports it.** The
	[client matrix](https://modelcontextprotocol.io/extensions/client-matrix) has no Skills support for Claude Code,
	Claude Desktop, Claude (web) or Visual Studio Code with GitHub Copilot, and does not list Visual Studio. The only
	support is partial: ChatGPT (a static import), fast-agent and MCP Inspector (verification). A community fork of
	Visual Studio Code has a prototype.
- **The C# SDK has it since v2.4.0.** The package `ModelContextProtocol.Extensions.Skills` is experimental
	(`MCPEXP005`). The API that shipped is from csharp-sdk#1993, not from #1864:
	`McpServerSkillPackage.Create(files, options)` builds a skill from bytes, `WithSkillPackages` registers it, and
	`WithSkillFromDirectory` and `WithSkillsFromSubdirectories` read from disk. `McpServerSkill.Create` only wraps a
	listing entry. The server uses it from version 0.3.0. A check by hand over stdio: the server declares the extension
	and `resources`, `skills/list` gives each skill with a SHA-256 manifest, and `resources/read` gives each
	`SKILL.md`. The SDK does not accept the protocol version `2026-07-28` through the `initialize` handshake (it gives
	error -32022 with `2025-11-25` as the newest), so a client that uses `initialize` negotiates `2025-11-25` and still
	gets the skills.
- **Before v2.4.0, the C# SDK had no release with it.** [csharp-sdk#1864](https://github.com/modelcontextprotocol/csharp-sdk/pull/1864)
	proposed a separate package, `ModelContextProtocol.Extensions.Skills`, beside `Extensions.Apps` and
	`Extensions.Tasks`, with a competing pull request (#1856).
- **Approval per skill adds a step for the user.** That is correct for content from outside, but a trap such as
	"never call `CloseAll`" must apply before the user approves anything. So those traps stay in the server
	instructions.

### Recommendation

Write the content once, in the extension's format, and serve it through a fallback until clients support the
extension.

1. Put each topic and workflow in `Source/InventorMcp.Server/Skills/<name>/SKILL.md`, with Agent Skills
	frontmatter. Embed the folder in the package, as `ServerInstructions.md` is today.
2. Serve it today through one small tool (ex. `inventor_skill` with `list` and `read`). Every client supports
	tools. Add one line to `ServerInstructions.md` that names the skills and says when to read each one.
3. When the SDK releases the extension, serve the same folder through it. Keep the tool until the clients the team
	uses are on the matrix, then remove it.
4. Keep the tool changes in section 1 as the first priority. They prevent errors, and the skills only explain them.

A Claude Code plugin with the same `SKILL.md` files is a third route, but it reaches only Claude Code, and the
team also uses Claude Desktop, Visual Studio and Visual Studio Code.

## Checks of the skill delivery

Headless Claude Code sessions started outside this repository, so no repository rule loaded:

- A snippet task (list the text and boolean parameters of a part), with only the list of skills in the
	instructions: no skill was read, and it took several snippets, the first with the trap that `interop` describes.
- The same task after the instructions said to read `interop` before the first snippet, and the tool description
	said so too: it read `interop`, then needed a second snippet, because a returned `List` came back as its type
	name. After the description said to return a string: `interop`, then one snippet, with the correct answer.
- A task to plan a rule edit, with no change allowed: it planned from the tool descriptions and read no skill.
- A task to do the rule edit on a test copy, after the description of `inventor_ilogic_rule_set` named its skill:
	it read `ilogic-rule-edit` first, then followed its steps (session, read, anchored change with backup and diff,
	read back).

By the user, with the same task on a master part (read only, rules off):

- Claude Desktop, Opus 5.5: "The tool description says to read the interop skill first, so I'll load it." Then
	one snippet with `GetTypeFromString(p.get_Units())`, and the correct parameters.
- Visual Studio, Copilot with Claude Sonnet 5: the correct parameters, but no `inventor_skill` call was visible,
	and it compared the unit text to "Boolean" and "Text". After a restart of the server connection, Visual Studio
	asked to trust the server again and listed the added tools as the change.

MCP Inspector (`npx @modelcontextprotocol/inspector --cli`) against the Debug build of the server, with Inventor
closed:

- `--method skills/list --verify --require-digests`: exit code 0, with no conformance errors. Each skill had no
	conformance finding and no frontmatter finding, and its `SKILL.md` had the status `verified` (size and SHA-256
	digest).
- `--method initialize`: protocol version `2025-11-25`, the capabilities `logging`, `resources` and `tools`, and
	the extension `io.modelcontextprotocol/skills`.
- `--method resources/list`: each `SKILL.md` file, with its name, its description and `text/markdown`. So a client
	with resource support shows the skills also when it does not support the extension.
- `--method tools/list --strict`: 0 errors, and a warning for each `type` that is an array (ex. `["string","null"]`),
	which the SDK writes for an optional parameter with the default `null`. It is legal JSON Schema, but a client that
	maps the schema to a dialect with one `type` can refuse it.

## Where the results go

This document stays in `Docs/Research/` as the evidence for the plan. It is not deleted with the plan.
When the plan is done:

- Move the decisions about tools, instructions and skills to `Docs/Architecture.md`.
- Move the facts that an agent on this repository needs to `.agents/rules/inventor-interop.md`.
- The guide content in section 3 then lives in the skill files themselves.
