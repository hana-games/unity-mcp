import asyncio
import time
from typing import Annotated, Any, Literal

from fastmcp import Context
from mcp.types import ToolAnnotations

from services.registry import mcp_for_unity_tool
from core.telemetry import is_telemetry_enabled, record_tool_usage
from services.tools import get_unity_instance_from_context
from transport.unity_transport import send_with_unity_instance
from transport.legacy.unity_connection import async_send_command_with_retry
import services.resources.editor_state as editor_state

# Entering or leaving play mode happens after the command returns (often across a domain reload): play and stop
# wait until the editor reports the new mode and is ready for tools, so the next call meets the state it expects.
PLAY_MODE_TIMEOUT_S = 60.0


async def wait_for_play_mode(ctx: Context, playing: bool, timeout_s: float = PLAY_MODE_TIMEOUT_S) -> tuple[bool, float]:
    """Poll the editor state until play mode is `playing`, settled and ready; (reached, elapsed seconds)."""
    start = time.monotonic()
    while time.monotonic() - start < timeout_s:
        try:
            state = await editor_state.get_editor_state(ctx)
            state = state.model_dump() if hasattr(state, "model_dump") else state
            data = (state or {}).get("data") or {}
            mode = ((data.get("editor") or {}).get("play_mode")) or {}
            advice = data.get("advice") or {}
            # A stale status (an unfocused editor refreshes slowly) is not busy: only real work blocks.
            ready = advice.get("ready_for_tools") is True or not (
                set(advice.get("blocking_reasons") or []) & {"compiling", "domain_reload", "running_tests", "asset_refresh"})
            if mode.get("is_playing") is playing and not mode.get("is_changing") and ready:
                return (True, time.monotonic() - start)
        except Exception:
            pass  # the bridge reconnects after a domain reload: not there yet
        await asyncio.sleep(0.25)
    return (False, time.monotonic() - start)

@mcp_for_unity_tool(
    description="Controls and queries the Unity editor's state and settings. Read-only actions: telemetry_status, telemetry_ping. Modifying actions: play, pause, stop, set_active_tool, add_tag, remove_tag, add_layer, remove_layer, deploy_package, restore_package, undo, redo. For prefab editing (open/save/close prefab stage), use manage_prefabs. deploy_package copies the configured MCPForUnity source folder into the project's installed package location (triggers recompile, no confirmation dialog). restore_package reverts to the pre-deployment backup. undo/redo perform Unity editor undo/redo and return the affected group name. play and stop return once the editor reports the new mode and is ready for the next call.",
    annotations=ToolAnnotations(
        title="Manage Editor",
        readOnlyHint=False,
        destructiveHint=True,
    ),
)
async def manage_editor(
    ctx: Context,
    action: Annotated[Literal["telemetry_status", "telemetry_ping", "play", "pause", "stop", "set_active_tool", "add_tag", "remove_tag", "add_layer", "remove_layer", "deploy_package", "restore_package", "undo", "redo"], "Get and update the Unity Editor state. deploy_package copies the configured MCPForUnity source into the project's package location (triggers recompile). restore_package reverts the last deployment from backup. undo/redo perform editor undo/redo. For prefab editing (open/save/close prefab stage), use manage_prefabs."],
    tool_name: Annotated[str,
                         "Tool name when setting active tool"] | None = None,
    tag_name: Annotated[str,
                        "Tag name when adding and removing tags"] | None = None,
    layer_name: Annotated[str,
                          "Layer name when adding and removing layers"] | None = None,
) -> dict[str, Any]:
    # Get active instance from request state (injected by middleware)
    unity_instance = await get_unity_instance_from_context(ctx)

    try:
        # Diagnostics: quick telemetry checks
        if action == "telemetry_status":
            return {"success": True, "telemetry_enabled": is_telemetry_enabled()}

        if action == "telemetry_ping":
            record_tool_usage("diagnostic_ping", True, 1.0, None)
            return {"success": True, "message": "telemetry ping queued"}

        # Prepare parameters, removing None values
        params = {
            "action": action,
            "toolName": tool_name,
            "tagName": tag_name,
            "layerName": layer_name,
        }
        params = {k: v for k, v in params.items() if v is not None}

        # Send command using centralized retry helper with instance routing
        response = await send_with_unity_instance(async_send_command_with_retry, unity_instance, "manage_editor", params)

        # Preserve structured failure data; unwrap success into a friendlier shape
        if isinstance(response, dict) and response.get("success"):
            message = response.get("message", "Editor operation successful.")
            if action in ("play", "stop"):
                playing = action == "play"
                reached, waited = await wait_for_play_mode(ctx, playing)
                if not reached:
                    return {"success": False, "message": f"{message} The editor did not report "
                            f"{'play' if playing else 'edit'} mode within {waited:.0f} s: read mcpforunity://editor/state "
                            "and read_console before going on."}
                message = f"{message} Ready after {waited:.1f} s."
            return {"success": True, "message": message, "data": response.get("data")}
        return response if isinstance(response, dict) else {"success": False, "message": str(response)}

    except Exception as e:
        return {"success": False, "message": f"Python error managing editor: {str(e)}"}
