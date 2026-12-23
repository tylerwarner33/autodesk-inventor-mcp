# Dedicated Tool Candidates

Created: 2026-11-16. Rewritten: 2026-12-23, after a second count of the audit logs.

Status: **open.** One item is left to build: the snippet helper `SaveDocument`. Server only, no add-in rebuild.

## Evidence

The audit logs from 2026-09-21 to 2026-12-23 have 5,655 different snippets, with the prelude and the comments removed. A
match is a text pattern, and the snippets of the server's own tools are in the count, so each number is an upper limit.

| Pattern | Different snippets | Note |
| --- | --- | --- |
| `Save`, `Save2` or `SaveAs` | 828 | 503 have a loop, 414 are longer than 15 lines, and only 4 read `SoftwareVersionSaved` |
| `SelectSet` | 8 | 1 reads a selection and does not make one |
| PDF export | 31 | 1 since the end of October |
| Place a component | 54 | |
| Suppress, visible or grounded | 233 | |

The harm is real: in one session a template was saved in a newer point release with no check, and the older release
that reads it could no longer open it.

## Decisions

| Work | Decision | Reason |
| --- | --- | --- |
| Save a document, with a release guard | **Build a prelude helper, `SaveDocument`** | Frequent, and a save in a newer release cannot be undone. Most saves are inside a longer snippet, so a separate tool would not be called |
| Read the user's selection | Dropped | Rare. Look at it again if a user wants to point at an object (ex. "this face") |
| Export a document to PDF | Dropped | Rare |
| Occurrence state, place a component, representations (the skill `assemblies`) | Wait | No session shows a problem that an example would prevent |
| Each other candidate | Dropped | Rare, or a tool or a helper covers it |

## Goal

A snippet that saves through the helper cannot change the release of a file unless the user agreed. Today only a line
in `ServerInstructions.md` and the skill `file-tools` tell the model to check it.

The helper does not stop a snippet that calls `Save()` itself. It makes the safe way the short way.

## The helper

```csharp
void SaveDocument(object document, bool allowReleaseChange = false, bool includeReferenced = false)
```

It throws before it writes any file when:

- The document was never saved (`FullFileName` is empty). The message says to use `SaveAs` with a path that the user gave.
- A document that it would write is not modifiable (`IsModifiable`).
- `includeReferenced` is false and a referenced document is dirty. The message lists those documents.
- A document that it would write was last saved in an older release than the Inventor that runs, and
	`allowReleaseChange` is false. The message gives the file and the two releases, and says to ask the user.

Then it calls `Save2(includeReferenced)`. `Save2` saves the dirty dependents by default, so always pass the argument.

Compare `Document.SoftwareVersionSaved` with `Application.SoftwareVersion`, by `Major` and then `Minor`. A newer point
release counts too, because the recorded damage came from one.

## Steps

1. Live checks first, with new test files only:
	- [ ] `SoftwareVersionSaved` of an open document that was saved in an older release and not yet saved in this one. It
		must give the older release. Compare it with `savedBy` of `inventor_file_info`.
	- [ ] `Minor` for two point releases of one year. If it does not tell them apart, find the member that does.
	- [ ] `Save2(false)` on an assembly with a dirty part: the part stays unsaved, and no dialog opens.
2. Add `SaveDocument` to `ScriptPrelude.csx`, and to `ScriptPrelude.HelperNames`.
3. Add it to the helper list in the description of `inventor_eval_csharp`, and to the table in `Skills/snippets/SKILL.md`.
4. Name it in the line about saving in `ServerInstructions.md`, and in "Saved versions and model states" of
	`Skills/file-tools/SKILL.md`. Visual Studio asks the user to trust the server again when
	`ServerInstructions.md` changes, so put other changes of that file in the same release.
5. Add an `Added` entry to `CHANGELOG.md` (a minor version). See `.agents/rules/changelog.md`.

## Tests

- **Unit:** a snippet that calls `SaveDocument` gets the prelude (`ScriptPreludeTests`).
- **Live:** a new part that was never saved is refused. After a `SaveAs`, a change and `SaveDocument` save it.
- **Live:** an assembly with a dirty part is refused, and saves both files with `includeReferenced`.
- **Live, with two releases installed:** a part saved in the older release is refused in the newer one, and its file
	does not change. With `allowReleaseChange` it is saved.

## When the plan is done

Delete this document.
