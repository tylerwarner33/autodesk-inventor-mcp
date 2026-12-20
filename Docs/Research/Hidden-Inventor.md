# Hidden Inventor

What an Inventor with no window does, measured live on 2026-12-19 with Inventor 2025.4, 2026.4 and 2027.2. The
decision is in `Docs/Architecture.md`, "A hidden Inventor is a separate process of one session".

## The start switch

| Start | Result |
| --- | --- |
| A hidden window request in the startup info (`SW_HIDE`) | Inventor ignores it. The main window and the Vault sign-in open. |
| `/Automation` | No window and no Vault sign-in. The add-ins load, the bridge answers, and the process stays with no COM client. |
| `/Automation -Embedding` | The same. |

## Windows slows a hidden Inventor

The server no longer assigns Explorer as the parent. The rows with Explorer, and the times of `inventor_start`, are from
before that change. As a child process, with power throttling off, `inventor_start` with `hidden` returned after 8 s
on 2025, 9 s on 2026 and 23 to 24 s on 2027 (2 starts on each release).

With Explorer as its parent and no window, Windows runs the process at a low power level. The time from the start to
the bridge pipe, for Inventor 2025:

| Start | Result |
| --- | --- |
| Hidden, Explorer as parent | No pipe in 20 to 25 s, in 3 of 3 starts. Through `inventor_start`, one opened its pipe after 117 s, and one had none when the wait of 45 s ended. |
| Hidden, Explorer as parent, power throttling off | 7.8 to 8.2 s, in 4 of 4 starts |
| Hidden, a console program as parent | 5.8 s |
| Normal window, Explorer as parent | 8.4 s |

So a hidden start is not faster than a normal one. `inventor_start` with `hidden` returned after 10 to 16 s on 2025,
after 15 to 21 s on 2026 (15 s for one normal start), and after 26 to 36 s on 2027.

## COM gives the hidden process away

With only an `/Automation` process of 2025 running, a program that created `Inventor.Application` got that process. It
could then quit it. After `CoSuspendClassObjects` in the hidden process, COM started its own Inventor instead.

## Dialogs, show, hide and close

| Action | Result |
| --- | --- |
| A message box with the hidden main window as owner | It opens on the screen, and the main window is disabled. |
| A WinForms dialog (ex. an iLogic rule error) | It opens on the screen, and the main window stays enabled. |
| `Application.Visible = true` | The window is painted the same as that of a normal start. |
| `Application.Visible = false` after that | The main window hides. Two or three small helper windows of Inventor (ex. 150 x 5 pixels) stay. |
| The close button, or `WM_CLOSE` | The window hides, and the process stays. |
| `Application.Quit()` from a snippet | The process exits. |
| A tree kill of the server process, with Explorer as the assigned parent | The hidden Inventor stays. |
| The end of the server, right after a start of 2027 | The quit took 8 s, because Inventor still finished its start. |
