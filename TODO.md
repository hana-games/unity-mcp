# TODO — what this fork supports for our use

Public-safe: no internal or other project names anywhere in this file (see AGENTS.md).

## Profiling over MCP — easy to invoke, with feedback and check states

- [x] `manage_profiler`: session, counters, memory snapshots taken, listed and compared, frame debugger.
- [x] `record_frames`: a run of frames read back in one call - times, allocations, UI Toolkit per phase, the worst frame's markers.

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
