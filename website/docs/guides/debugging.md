---
id: debugging
slug: /guides/debugging
title: Debugging a Game
sidebar_label: Debugging a Game
description: Which call answers which question about a running game or a debug build - slow frames, memory, draw calls, UI Toolkit, Project Auditor.
---

# Debugging a Game

The editor itself does not answer, or a call fails for no clear reason: call [`doctor`](/reference/tools/core/doctor). The rest of this page is about the game.

Ask one question first; each of these answers it in one call, and names what to open next. Details are on request, in pages.

| The question | The call |
| --- | --- |
| Why is it slow? | `manage_profiler(action="analyze_frames", frames=120)` |
| What fills the memory? | `manage_profiler(action="memory_analyze")` |
| Why so many draw calls? | `manage_profiler(action="frame_debugger_analyze")` |
| Why does this button not react? | `debug_ui(action="why_no_press", selector="#play")` |
| What overlaps or goes past its parent? | `debug_ui(action="layout", view="overlaps")` |
| Why does it look like that? | `debug_ui(action="inspect", selector="#play")` |
| What is wrong in the project? | `project_audit(action="run")` |
| What does the phone or PC build say? | `debug_player(action="connect")`, then `log`, then any call above |

The tools are in the groups `profiling` and `ui`: `manage_tools(action="activate", group="profiling")` when they are not listed.
Enter Play mode first (`manage_editor(action="play")`), or the answers are about the editor, not the game.

## Slow frames

```python
manage_profiler(action="analyze_frames", frames=120, budget_ms=16.6)   # verdict, hot path, by_time, by_allocation
manage_profiler(action="get_frame", frame=812, depth=6)                 # the call tree of one frame
manage_profiler(action="get_frame", frame=812, path="Shop.Refresh", sort_by="allocations")
manage_profiler(action="get_frame", frame=812, thread="Render Thread")
```

- The profiler's own cost is left out of the work (`profiler_ms`), and so is waiting (`wait_ms`).
- Prove a repair: `capture_save` before, repair, record, `capture_save` after, then `capture_compare(capture_a, capture_b)`.
- A capture saved from Unity's Profiler window, or by its separate process (`open_standalone_profiler`), is read with `capture_load`.

## Memory

```python
manage_profiler(action="memory_analyze")                       # takes a snapshot, then by type, biggest, duplicates
manage_profiler(action="memory_objects", type="Texture2D")     # the biggest first
manage_profiler(action="memory_holders", object="1234")        # what keeps it alive, down from the static field or scene object
```

- A leak: snapshot, do the thing a few times, snapshot again, `memory_compare_snapshots(snapshot_a, snapshot_b)`; what grew is the leak,
  and `memory_holders` on one of them says what to release.
- In the editor, the numbers hold the editor's own memory too. The sizes that matter are those of a build: connect one with `debug_player`.

## Draw calls

```python
manage_profiler(action="frame_debugger_analyze")                      # by shader, why batches break, the most repeated
manage_profiler(action="frame_debugger_get_event", index=42)          # one event whole, with the picture at that point
manage_profiler(action="frame_debugger_get_event", index=42, properties=True, picture=False)
```

The game is paused while a frame is read, and goes on by itself after.

## UI Toolkit

```python
debug_ui(action="tree", selector=".shop", depth=5)
debug_ui(action="inspect", selector=".shop Button#buy", property="margin")   # the rules, the winner first, file and line
debug_ui(action="try_style", selector="#buy", styles={"width": "50%"})       # look at it, then write it in the USS
debug_ui(action="layout", selector=".shop", view="spacing")                  # the boxes over the game: take a screenshot
debug_ui(action="isolate", selector=".shop .offer")                         # that part alone, where it stands
debug_ui(action="revert_styles")                                            # styles, views and parts, all put back
```

## A debug build

It must be a **development build**. On this computer, start it from here; on a phone, plug it in or put it on the same network, and open it.

```python
debug_player(action="start", path="Builds/Windows/Game.exe")   # this project's builds only; connects by itself
debug_player(action="list")                                    # what answers: phones, consoles, other computers
debug_player(action="connect", player="Pixel")
debug_player(action="log", problems_only=True)                 # exceptions with their stack; after=<number> reads on
debug_player(action="log", source="file")                      # what a build of this computer left after a crash
debug_player(action="disconnect")
```

`start` makes the build call this editor, so it connects even where the network finds nothing. When a phone or another computer is never
found on Windows, the ports Unity looks on may be reserved by virtual machines or containers: the answer says so.

Always disconnect at the end: until then the profiler reads the player, not the editor. `stop` closes only the build started here.

**Not possible from here**: breakpoints and stepping (attach an IDE to the build), and the pictures of a player's Frame Debugger events.

## Project Auditor (Unity 6000.6 and later)

It needs its rules, a package that comes with the editor: `manage_packages(action="add_package", package="com.unity.project-auditor-rules")`.

```python
project_audit(action="run", subjects=["code"], areas=["CPU", "Memory"])   # by rule, the gravest first
project_audit(action="issues", rule="PAC2001")        # every file and line
project_audit(action="issues", only_new=True)         # what appeared since the audit before
```

An audit of the code compiles every assembly again and takes minutes, during which the editor answers nothing: ask for `subjects=["settings"]`,
`["assets"]` or `["scenes"]` alone when that is the question. `run` answers that it still runs, and `status` waits for it.
