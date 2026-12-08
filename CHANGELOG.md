# Changelog

The source of truth is [`web/changelog.json`](web/changelog.json) (English + Turkish, shown in Settings → About).
Every release needs an entry there first: the self-test fails when the top entry does not match the version being built,
and the release workflow turns that entry into the GitHub release notes.

## 0.1.6 · 2026-12-08

- Notification panel: opening a picture or video big no longer flickers. The panel first dims into the viewer's dark ground, and the screen switches only once the big view is really drawn, so no frame shows the panel stretched across the display or an old frame in the corner. Closing goes back the same way.
- Notification panel: the panel no longer slides in as an empty dark box for its first frames; the slide starts once the panel is actually drawn.
- Notification panel: moving straight from one job ring to the next on the closed handle now shows the second hover box whole (it used to come out cut off), and an open box follows the job's progress.
- Notification panel: job cards read at a glance on both card sizes: the project on top, the job's title on up to two lines, and what it is doing right now underneath. A job with no percentage turns its ring slowly and shows how long it has been running (45 s, 12 min, 1 h 5 min); the handle's hover box shows the same.

## 0.1.5 · 2026-12-08

- Notification panel: the handle now sits right on the edge of the display while the panel is closed, instead of floating a little inside it. The open panel keeps its small gap.

## 0.1.4 · 2026-12-08

- Notification panel: a panel on the edge of a display where Claude shows you things instead of leaving a file path or opening a window. Images, videos, links, files and short notes arrive as cards; click a card to open it, swipe it sideways to dismiss it, middle-click it to keep it for later.
- Running jobs (downloads, renders, multi-step work) show as small progress rings with a real percentage or step count; a finished job becomes a star in the day's constellation.
- Cards that need a look open the panel by themselves (never over a full-screen game or video, never stealing focus); quiet ones only count on the handle. While closed, a small handle on the edge shows the running jobs and unread cards; hover it for details, drag it along the edge to move it.
- Anything can feed the panel by dropping a JSON file into %APPDATA%\Clauding\notify\inbox. While the panel runs it touches notify\alive every 30 seconds, so senders know someone is reading.
- Settings has a Notification panel card: pick the display on a drawing of your monitors, the left or right edge, whether cards open it, when it closes again, and whether the handle is always shown. Try it, clear the cards or open the inbox from there.
- New shortcut Ctrl+Win+Alt+B (and a tray menu item) opens or closes the panel.

## 0.1.3 · 2026-12-03

- Clauding now only takes terminal windows that run Claude (or that it opened). A Windows Terminal you open for a build or ssh is left alone; start claude in it and it joins. Settings → Terminal has a switch for the old "every Windows Terminal window" behaviour.
- A – button at the right of the top bar hides every Claude (Ctrl+Win+Alt+H and the taskbar button do the same).
- Crash guard: if Clauding is killed or crashes, your terminals get their taskbar buttons back.
- Reopen last conversations: after a restart Clauding offers to bring back the conversations that were open (claude --resume), from a balloon or the tray menu.
- Windows notification when a Claude needs your answer while you are in another app; click it to jump there. Settings → General (needs answer / also finished / off).
- Optional usage meter in the top bar: 5-hour and weekly limits as green-to-red bars with their reset time (off by default, Settings → General).
- Narrow screens (a portrait monitor): the top bar gets a second row for the counts and the usage meter instead of cutting them off; the panel button no longer shows up when there is no panel.
- The layout buttons now work on a portrait screen too: a portrait area keeps its own layout (rows by default), separate from the landscape one.
- Layout is put back after the PC wakes up or is unlocked.
- Updates are checked every 12 hours and after waking up, not only at start; each version is announced once.
- Optional custom panel: a local HTML page that unfolds from the middle of the top bar (setting OzelPanel).
- Quit asks what to do with open terminals: leave them as normal windows (title bar and taskbar button back) or close them.
- Much lighter on the GPU: looping animations are capped at 60 fps (the drifting light at 5 fps) instead of the display's refresh rate. On a 240 Hz screen the scene went from about 20 % to 3 % GPU.

## 0.1.2 · 2026-11-11

- Fix: after an update was downloaded, the next Claude prompt could close Clauding instead of restarting it. Updates now install only when Clauding itself starts, quits or restarts from the tray.
- Updating from 0.1.1 to this version brings Clauding back up on its own if it closed.

Known issue: the full-screen peek (hovering over the small picture) does not show yet.

## 0.1.1 · 2026-11-11

- Your tiled Claudes now share one Clauding button on the taskbar instead of one button each. Click it to bring them all forward, click again to hide them, once more to bring them back.
- Hovering the button shows a small picture of your Claudes.
- Detached terminals, and ones you minimize on their own, keep their own taskbar button so you can always find them.
- New setting: General → One taskbar button (on by default).
- Settings → About now lists what's new.

Known issue: the full-screen peek (hovering over the small picture) does not show yet.

## 0.1.0 · 2026-11-11

- First public release.
