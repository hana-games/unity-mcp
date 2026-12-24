---
title: debug_player
sidebar_label: debug_player
description: "Debugs the game outside the editor: a development build on this computer, on a phone, or on the network."
---

# `debug_player`

> **Auto-generated** from the Python tool registry. Do not hand-edit outside `<!-- examples:start --><!-- examples:end -->` blocks — the generator (`tools/generate_docs_reference.py`) will overwrite them.

**Group:** `profiling` &nbsp;·&nbsp; **Module:** `services.tools.debug_player`

## Description

Debugs the game outside the editor: a development build on this computer, on a phone, or on the network. Once connected, manage_profiler reads that game (analyze_frames, memory_analyze, frame_debugger_analyze).

- list: the development builds that answer
- connect: attach to one (player, or address for an IP); needed only when it was not started here
- start: run a build made for this computer and connect to it (path)
- log: what the build writes, exceptions included (problems_only, filter_text, after, count, clear); source=file reads the log the last run left on this computer, after a crash
- status, disconnect
- stop: close the build started here, never another one

Breakpoints are not possible from here: they need a debugger such as an IDE attached to the build.

## Parameters

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `action` | `Literal['list', 'connect', 'disconnect', 'status', 'log', 'start', 'stop']` | yes | What to do. |
| `player` | `str \| None` | — | Player number from list, or part of its name. |
| `address` | `str \| None` | — | IP address of a player that list does not show. |
| `path` | `str \| None` | — | Build to start: the executable, or the .app on macOS. |
| `source` | `Literal['live', 'file'] \| None` | — | Where log reads: the connected player (default), or the log file on this computer. |
| `problems_only` | `bool \| None` | — | Only errors, exceptions and failed assertions. |
| `filter_text` | `str \| None` | — | Only lines containing this. |
| `after` | `int \| None` | — | Only lines after this number, to read on from the last look. |
| `count` | `int \| None` | — | At most this many lines, the last ones (default 50). |
| `clear` | `bool \| None` | — | Forget the lines once read. |

## Returns

A `dict` containing the Unity response. The exact shape depends on the action.

## Examples

<!-- examples:start -->
*No examples yet. Add usage examples here — they will be preserved across regenerations.*
<!-- examples:end -->

