# TODO — what this fork supports for our use

Public-safe: no internal or other project names anywhere in this file (see AGENTS.md).

## Profiling over MCP — easy to invoke, with feedback and check states

- [ ] **Profiler core tools**: start/stop a recording, add custom markers; every call returns a status
  payload (recording on/off, samples captured, where the capture is saved).
- [ ] **`profiler_status` check tool**: reports whether a capture is running and whether a saved capture
  exists and is readable — the "check state" for agents and humans.
- [ ] **Memory profiler**: capture a snapshot (total/reserved memory, largest allocations), save it next to
  the session, and a check tool that confirms the snapshot file exists and parses.
- [ ] **UI Toolkit profiler**: frame timings per phase (layout, style, paint, event handling) for the
  visible panels, long-frame flags; check tool reporting frames captured / worst frame.
- [ ] **General Unity profiler window support**: CPU usage per frame, render thread, GC allocations; surfaced
  as structured reads, not raw logs.

## Capture and console

- [x] Custom tools return images: a result whose data carries `imageBase64` (and optionally `imageMimeType`,
  e.g. `image/jpeg`) reaches the agent as an image block, like the built-in screenshot tools.
- [x] The package runs this fork's own server: a stable release launches `uvx --from
  git+https://github.com/hana-games/unity-mcp@v<version>#subdirectory=Server` (the PyPI name is upstream's).
- [ ] Screenshot/capture tool wired to the project's own framed-shot flow (virtual camera), with progress
  feedback per shot.
- [ ] Console reader: Unity console errors/warnings as structured events (type, message, stacktrace
  presence), with a count check tool.

## Housekeeping

- [ ] Follow upstream `beta` improvements and merge them into `main`; default branch is `main` (stable releases).
