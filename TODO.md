# TODO — what this fork supports for our use

Public-safe: no internal or other project names anywhere in this file (see AGENTS.md).

## Still to check in Unity (10.7)

- [ ] The package's whole EditMode suite in Unity: only the tests of the debugging tools and of the bridge were run there (23).
- [ ] The package in a real game project, with its own tools added next to ours.
- [ ] `debug_player` with a phone.
- [ ] `refresh_unity` in an editor: nothing changed reloads nothing, one changed script reloads once, `force` always does.
- [ ] Two agents on one stdio connection with two real editors, a package's own tools included (proven with stand-in editors).

## Debugging a running game - one call answers one question

- [x] Slow frames: `manage_profiler` `analyze_frames` (hot path, by time, by allocation, what recurs), `get_frame`, captures saved,
  loaded and compared, `record_frames` for UI Toolkit per phase.
- [x] Memory: `memory_analyze`, `memory_objects`, `memory_holders` (the path from a static field or a scene object), comparison
  of two snapshots. The snapshot file is read here, without the Memory Profiler package.
- [x] Frame Debugger: `frame_debugger_analyze`, one event whole with its picture.
- [x] The layout of a live screen (`debug_ui` `layout`, `isolate`): views drawn over the game, and what overlaps.
- [x] UI Toolkit debugger (`debug_ui`), Project Auditor (`project_audit`, Unity 6000.6 and later), a development build
  (`debug_player`).
- [ ] Not possible from here: breakpoints and stepping in a build (an IDE does it), the picture of a player's Frame Debugger event.
- [ ] Unity's internal types are read in `MCPForUnity/Editor/Helpers/Internals` only (Frame Debugger, UI Toolkit styles): each new
  Unity is checked by `DebugToolsTests.ThisUnity_StillHasWhatTheToolsRead`, and the tools refuse by naming what is missing.

## Several editors open

- [x] Every tool declares `unity_instance`, so agents sharing one connection each reach their own project. A client can be tied to
  one project (`X-Unity-Project`, or `UNITY_MCP_PROJECT` over stdio), a session's choice is not moved by accident, every
  answer names the project it came from (`unity_project`).
- [x] A project is shown with its product name and path, and chosen by either. A command whose editor is closed or restarting is
  never sent to another one.
- [x] Several agents over stdio: listing the editors no longer cuts off another agent's command, a busy or reloading editor stays
  listed, and one that is slow to greet is waited for.
- [x] A dialog open in the editor is told at once, with its title and buttons, instead of a silent wait of minutes (Windows).
- [ ] The same on macOS and Linux: the window list needs a permission there (`Server/src/transport/editor_dialog.py`).

## Capture and console

- [x] Custom tools return images: a result whose data carries `imageBase64` (and optionally `imageMimeType`,
  e.g. `image/jpeg`) reaches the agent as an image block, like the built-in screenshot tools.
- [x] The package runs this fork's own server: a stable release launches `uvx --from
  git+https://github.com/hana-games/unity-mcp@v<version>#subdirectory=Server` (the PyPI name is upstream's).
- [ ] Screenshot/capture tool wired to the project's own framed-shot flow (virtual camera), with progress
  feedback per shot.
- [x] Console reader: `read_console` gives typed entries, the most recent first within a count, with their stack on demand.

## Housekeeping

- [ ] Follow upstream `beta` improvements and merge them into `main`; default branch is `main` (stable releases).
