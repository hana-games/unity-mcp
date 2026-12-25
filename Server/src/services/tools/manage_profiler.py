from typing import Annotated, Any, Literal, Optional

from fastmcp import Context
from fastmcp.server.server import ToolResult
from mcp.types import ToolAnnotations

from services.registry import mcp_for_unity_tool
from services.tools import get_unity_instance_from_context
from services.tools.utils import extract_screenshot_images
from transport.unity_transport import send_with_unity_instance
from transport.legacy.unity_connection import async_send_command_with_retry

SESSION_ACTIONS = [
    "profiler_start", "profiler_stop", "profiler_status", "profiler_set_areas",
]

COUNTER_ACTIONS = [
    "record_frames", "get_frame_timing", "get_counters", "get_object_memory",
]

FRAME_ACTIONS = [
    "analyze_frames", "get_frame", "capture_save", "capture_load", "capture_list", "capture_compare",
    "open_standalone_profiler",
]

MEMORY_SNAPSHOT_ACTIONS = [
    "memory_take_snapshot", "memory_list_snapshots", "memory_compare_snapshots",
    "memory_analyze", "memory_objects", "memory_holders",
]

FRAME_DEBUGGER_ACTIONS = [
    "frame_debugger_enable", "frame_debugger_disable", "frame_debugger_get_events",
    "frame_debugger_analyze", "frame_debugger_get_event",
]

UTILITY_ACTIONS = ["ping"]

# A snapshot of a large game takes longer than the server's usual wait for an answer.
LONG_ACTIONS = {"memory_take_snapshot", "memory_analyze", "memory_objects", "memory_holders", "memory_compare_snapshots", "capture_compare"}
LONG_SECONDS = 180

ALL_ACTIONS = (
    UTILITY_ACTIONS + SESSION_ACTIONS + COUNTER_ACTIONS + FRAME_ACTIONS
    + MEMORY_SNAPSHOT_ACTIONS + FRAME_DEBUGGER_ACTIONS
)


@mcp_for_unity_tool(
    group="profiling",
    description=(
        "Finds why a game is slow or heavy: Profiler, memory snapshots and Frame Debugger, on the game in Play mode, "
        "on the editor otherwise, or on a development build connected with debug_player.\n\n"
        "START WITH ONE OF THESE, each answers in one call:\n"
        "- analyze_frames: why a frame is slow. Records frames (frames=N) or reads those already held; the hot path, what costs "
        "most by time and by allocations, waits, GPU time (top, budget_ms, frame)\n"
        "- memory_analyze: what fills the memory. Takes a snapshot, or reads snapshot_path; totals by type, biggest objects, "
        "duplicates (top, include_editor)\n"
        "- frame_debugger_analyze: what is drawn. Draw calls by shader, why batches break, the most repeated (top, max_events)\n\n"
        "FRAMES:\n"
        "- get_frame: one frame's call tree (frame, path, depth, min_ms, sort_by=time|allocations, thread; paged)\n"
        "- capture_save, capture_load, capture_list, capture_compare: captures as files, also those of the Profiler window "
        "(capture_path; capture_a, capture_b)\n"
        "- open_standalone_profiler: Unity's Profiler window in a process of its own\n"
        "- record_frames: frame times and UI Toolkit per phase: bindings, animation, style, layout, paint (frames, top, budget_ms)\n"
        "- get_frame_timing: FrameTimingManager data\n"
        "- get_counters: counters by category (category, counters)\n\n"
        "MEMORY:\n"
        "- memory_objects: the objects of a snapshot (type, name; paged)\n"
        "- memory_holders: what keeps an object alive, up to the static field or scene object (object)\n"
        "- memory_compare_snapshots: what appeared, grew or went (snapshot_a, snapshot_b)\n"
        "- memory_take_snapshot, memory_list_snapshots, get_object_memory\n\n"
        "FRAME DEBUGGER:\n"
        "- frame_debugger_get_events: the events in order (paged)\n"
        "- frame_debugger_get_event: one event: shader, pass, keywords, state, why it is not batched, and the picture at that "
        "point (index, properties, picture, max_resolution)\n"
        "- frame_debugger_enable, frame_debugger_disable: the actions above turn it on and off by themselves\n\n"
        "SESSION: profiler_start (log_file, enable_callstacks), profiler_stop, profiler_status, profiler_set_areas (areas)"
    ),
    annotations=ToolAnnotations(
        title="Manage Profiler",
        destructiveHint=False,
        readOnlyHint=False,
    ),
)
async def manage_profiler(
    ctx: Context,
    action: Annotated[str, "The profiler action to perform."],
    category: Annotated[Optional[str], "Profiler category name for get_counters (e.g. Render, Scripts, Memory, Physics)."] = None,
    counters: Annotated[Optional[list[str]], "Specific counter names for get_counters. Omit to read all in category."] = None,
    object_path: Annotated[Optional[str], "Scene hierarchy or asset path for get_object_memory."] = None,
    log_file: Annotated[Optional[str], "Path to .raw file for profiler_start recording."] = None,
    enable_callstacks: Annotated[Optional[bool], "Enable allocation callstacks for profiler_start."] = None,
    areas: Annotated[Optional[dict[str, bool]], "Dict of area name to bool for profiler_set_areas."] = None,
    snapshot_path: Annotated[Optional[str], "Output path for memory_take_snapshot."] = None,
    search_path: Annotated[Optional[str], "Search directory for memory_list_snapshots."] = None,
    snapshot_a: Annotated[Optional[str], "First snapshot path for memory_compare_snapshots."] = None,
    snapshot_b: Annotated[Optional[str], "Second snapshot path for memory_compare_snapshots."] = None,
    frames: Annotated[Optional[int], "How many frames to record for analyze_frames or record_frames (default 120, at most 300)."] = None,
    top: Annotated[Optional[int], "How many rows each list of an analysis gives."] = None,
    budget_ms: Annotated[Optional[float], "The time a frame may take (default 16.67)."] = None,
    page_size: Annotated[Optional[int], "Page size of a paged list."] = None,
    cursor: Annotated[Optional[int], "Where a paged list goes on: the answer's next_cursor."] = None,
    frame: Annotated[Optional[int], "Frame number for analyze_frames or get_frame."] = None,
    thread: Annotated[Optional[str], "Thread name for get_frame (default the main thread), such as Render Thread."] = None,
    path: Annotated[Optional[str], "Marker get_frame opens the tree at: its name or a part of it, or several joined by /."] = None,
    depth: Annotated[Optional[int], "How many levels get_frame goes down (default 4)."] = None,
    min_ms: Annotated[Optional[float], "The smallest marker get_frame shows (default 0.01)."] = None,
    sort_by: Annotated[Optional[Literal["time", "allocations"]], "Order of get_frame."] = None,
    capture_path: Annotated[Optional[str], "Profiler capture (.data or .raw) for capture_save and capture_load; a bare name is in ProfilerCaptures/."] = None,
    capture_a: Annotated[Optional[str], "The capture before, for capture_compare."] = None,
    capture_b: Annotated[Optional[str], "The capture after, for capture_compare."] = None,
    type: Annotated[Optional[str], "Type name for memory_objects and memory_holders, such as Texture2D."] = None,
    name: Annotated[Optional[str], "Part of a name for memory_objects."] = None,
    object: Annotated[Optional[str], "Object number from a memory list, or its name, for memory_holders."] = None,
    include_editor: Annotated[Optional[bool], "Count the editor's own objects in memory answers (default false)."] = None,
    index: Annotated[Optional[int], "Event number for frame_debugger_get_event."] = None,
    properties: Annotated[Optional[bool], "Add the shader's textures, floats, vectors and buffers to frame_debugger_get_event."] = None,
    picture: Annotated[Optional[bool], "Join the picture at that event (default true)."] = None,
    max_resolution: Annotated[Optional[int], "Longest side of the picture."] = None,
    max_events: Annotated[Optional[int], "How many events frame_debugger_analyze reads."] = None,
) -> dict[str, Any] | ToolResult:
    action_lower = action.lower()
    if action_lower not in ALL_ACTIONS:
        return {
            "success": False,
            "message": f"Unknown action '{action}'. Valid actions: {', '.join(ALL_ACTIONS)}",
        }

    unity_instance = await get_unity_instance_from_context(ctx)

    params_dict: dict[str, Any] = {"action": action_lower}

    param_map = {
        "category": category, "counters": counters,
        "object_path": object_path,
        "log_file": log_file, "enable_callstacks": enable_callstacks,
        "areas": areas,
        "snapshot_path": snapshot_path, "search_path": search_path,
        "snapshot_a": snapshot_a, "snapshot_b": snapshot_b,
        "frames": frames, "top": top, "budget_ms": budget_ms,
        "page_size": page_size, "cursor": cursor,
        "frame": frame, "thread": thread, "path": path, "depth": depth, "min_ms": min_ms, "sort_by": sort_by,
        "capture_path": capture_path, "capture_a": capture_a, "capture_b": capture_b,
        "type": type, "name": name, "object": object, "include_editor": include_editor,
        "index": index, "properties": properties, "picture": picture, "max_resolution": max_resolution,
        "max_events": max_events,
    }
    for key, val in param_map.items():
        if val is not None:
            params_dict[key] = val

    if action_lower in LONG_ACTIONS:
        params_dict["timeout_seconds"] = LONG_SECONDS

    result = await send_with_unity_instance(
        async_send_command_with_retry, unity_instance, "manage_profiler", params_dict
    )
    if not isinstance(result, dict):
        return {"success": False, "message": str(result)}
    return extract_screenshot_images(result) or result
