---
title: manage_profiler
sidebar_label: manage_profiler
description: "Finds why a game is slow or heavy: Profiler, memory snapshots and Frame Debugger, on the game in Play mode, on the editor otherwise, or on a development build connected with debug_player."
---

# `manage_profiler`

> **Auto-generated** from the Python tool registry. Do not hand-edit outside `<!-- examples:start --><!-- examples:end -->` blocks — the generator (`tools/generate_docs_reference.py`) will overwrite them.

**Group:** `profiling` &nbsp;·&nbsp; **Module:** `services.tools.manage_profiler`

## Description

Finds why a game is slow or heavy: Profiler, memory snapshots and Frame Debugger, on the game in Play mode, on the editor otherwise, or on a development build connected with debug_player.

START WITH ONE OF THESE, each answers in one call:
- analyze_frames: why a frame is slow. Records frames (frames=N) or reads those already held; the hot path, what costs most by time and by allocations, waits, GPU time (top, budget_ms, frame)
- memory_analyze: what fills the memory. Takes a snapshot, or reads snapshot_path; totals by type, biggest objects, duplicates (top, include_editor)
- frame_debugger_analyze: what is drawn. Draw calls by shader, why batches break, the most repeated (top, max_events)

FRAMES:
- get_frame: one frame's call tree (frame, path, depth, min_ms, sort_by=time|allocations, thread; paged)
- capture_save, capture_load, capture_list, capture_compare: captures as files, also those of the Profiler window (capture_path; capture_a, capture_b)
- open_standalone_profiler: Unity's Profiler window in a process of its own
- record_frames: frame times and UI Toolkit per phase: bindings, animation, style, layout, paint (frames, top, budget_ms)
- get_frame_timing: FrameTimingManager data
- get_counters: counters by category (category, counters)

MEMORY:
- memory_objects: the objects of a snapshot (type, name; paged)
- memory_holders: what keeps an object alive, up to the static field or scene object (object)
- memory_compare_snapshots: what appeared, grew or went (snapshot_a, snapshot_b)
- memory_take_snapshot, memory_list_snapshots, get_object_memory

FRAME DEBUGGER:
- frame_debugger_get_events: the events in order (paged)
- frame_debugger_get_event: one event: shader, pass, keywords, state, why it is not batched, and the picture at that point (index, properties, picture, max_resolution)
- frame_debugger_enable, frame_debugger_disable: the actions above turn it on and off by themselves

SESSION: profiler_start (log_file, enable_callstacks), profiler_stop, profiler_status, profiler_set_areas (areas)

## Parameters

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `action` | `str` | yes | The profiler action to perform. |
| `category` | `str \| None` | — | Profiler category name for get_counters (e.g. Render, Scripts, Memory, Physics). |
| `counters` | `list[str] \| None` | — | Specific counter names for get_counters. Omit to read all in category. |
| `object_path` | `str \| None` | — | Scene hierarchy or asset path for get_object_memory. |
| `log_file` | `str \| None` | — | Path to .raw file for profiler_start recording. |
| `enable_callstacks` | `bool \| None` | — | Enable allocation callstacks for profiler_start. |
| `areas` | `dict[str, bool] \| None` | — | Dict of area name to bool for profiler_set_areas. |
| `snapshot_path` | `str \| None` | — | Output path for memory_take_snapshot. |
| `search_path` | `str \| None` | — | Search directory for memory_list_snapshots. |
| `snapshot_a` | `str \| None` | — | First snapshot path for memory_compare_snapshots. |
| `snapshot_b` | `str \| None` | — | Second snapshot path for memory_compare_snapshots. |
| `frames` | `int \| None` | — | How many frames to record for analyze_frames or record_frames (default 120, at most 300). |
| `top` | `int \| None` | — | How many rows each list of an analysis gives. |
| `budget_ms` | `float \| None` | — | The time a frame may take (default 16.67). |
| `page_size` | `int \| None` | — | Page size of a paged list. |
| `cursor` | `int \| None` | — | Where a paged list goes on: the answer's next_cursor. |
| `frame` | `int \| None` | — | Frame number for analyze_frames or get_frame. |
| `thread` | `str \| None` | — | Thread name for get_frame (default the main thread), such as Render Thread. |
| `path` | `str \| None` | — | Marker get_frame opens the tree at: its name or a part of it, or several joined by /. |
| `depth` | `int \| None` | — | How many levels get_frame goes down (default 4). |
| `min_ms` | `float \| None` | — | The smallest marker get_frame shows (default 0.01). |
| `sort_by` | `Literal['time', 'allocations'] \| None` | — | Order of get_frame. |
| `capture_path` | `str \| None` | — | Profiler capture (.data or .raw) for capture_save and capture_load; a bare name is in ProfilerCaptures/. |
| `capture_a` | `str \| None` | — | The capture before, for capture_compare. |
| `capture_b` | `str \| None` | — | The capture after, for capture_compare. |
| `type` | `str \| None` | — | Type name for memory_objects and memory_holders, such as Texture2D. |
| `name` | `str \| None` | — | Part of a name for memory_objects. |
| `object` | `str \| None` | — | Object number from a memory list, or its name, for memory_holders. |
| `include_editor` | `bool \| None` | — | Count the editor's own objects in memory answers (default false). |
| `index` | `int \| None` | — | Event number for frame_debugger_get_event. |
| `properties` | `bool \| None` | — | Add the shader's textures, floats, vectors and buffers to frame_debugger_get_event. |
| `picture` | `bool \| None` | — | Join the picture at that event (default true). |
| `max_resolution` | `int \| None` | — | Longest side of the picture. |
| `max_events` | `int \| None` | — | How many events frame_debugger_analyze reads. |

## Returns

A `dict` containing the Unity response. The exact shape depends on the action.

## Examples

<!-- examples:start -->
*No examples yet. Add usage examples here — they will be preserved across regenerations.*
<!-- examples:end -->

