from typing import Annotated, Any
from types import SimpleNamespace

from fastmcp import Context
from mcp.types import ToolAnnotations

from services.registry import mcp_for_unity_tool
from transport.legacy.unity_connection import get_unity_connection_pool
from transport.unity_instance_middleware import get_unity_instance_middleware
from transport.plugin_hub import PluginHub
from core.config import config
from transport import target


@mcp_for_unity_tool(
    unity_target=None,
    group=None,
    description=(
        "Choose the Unity editor this whole connection works on. Accepts Name@hash, a hash prefix, the product name, "
        "your own folder when the project is in it, or a port number (stdio only). "
        "Every agent sharing the connection gets this choice: with several projects open, pass unity_instance on each call instead."
    ),
    annotations=ToolAnnotations(
        title="Set Active Instance",
        # Changes session-local routing only; touches nothing in the project.
        readOnlyHint=False,
        destructiveHint=False,
        idempotentHint=True,
        openWorldHint=False,
    ),
)
async def set_active_instance(
        ctx: Context,
        instance: Annotated[str, "Target project: Name@hash, hash prefix, product name, a folder around or inside it, or port number (stdio)"],
        switch: Annotated[bool, "Move the connection from the project it already chose, for every agent on it"] = False,
) -> dict[str, Any]:
    transport = (config.transport_mode or "stdio").lower()

    # Port number shorthand (stdio only) — resolve to Name@hash via pool discovery
    value = (instance or "").strip()
    if value.isdigit():
        if transport == "http":
            return {
                "success": False,
                "error": f"Port-based targeting ('{value}') is not supported in HTTP transport mode. "
                         "Use Name@hash or a hash prefix. Read mcpforunity://instances for available instances."
            }
        port_int = int(value)
        pool = get_unity_connection_pool()
        instances = pool.discover_all_instances(force_refresh=True)
        try:
            match = next((inst for inst in instances if getattr(inst, "port", None) == port_int), None) or target.pick(value, instances)
        except ValueError as several:
            return {"success": False, "error": str(several)}
        if match is None:
            available = ", ".join(
                f"{inst.id} (port {getattr(inst, 'port', '?')})" for inst in instances
            ) or "none"
            return {
                "success": False,
                "error": f"No Unity instance found on port {value}. Available: {available}."
            }
        return await _choose(ctx, match, switch, instances)

    # Discover running instances based on transport
    if transport == "http":
        # In remote-hosted mode, filter sessions by user_id
        user_id = (await ctx.get_state(
            "user_id")) if config.http_remote_hosted else None
        sessions_data = await PluginHub.get_sessions(user_id=user_id)
        sessions = sessions_data.sessions
        instances = []
        for session_id, session in sessions.items():
            project = session.project or "Unknown"
            hash_value = session.hash
            if not hash_value:
                continue
            inst_id = f"{project}@{hash_value}"
            instances.append(SimpleNamespace(
                id=inst_id,
                hash=hash_value,
                name=project,
                path=session.path,
                session_id=session_id,
            ))
    else:
        pool = get_unity_connection_pool()
        instances = pool.discover_all_instances(force_refresh=True)

    if not instances:
        return {
            "success": False,
            "error": "No Unity instances are currently connected. Start Unity and press 'Start Session'."
        }
    ids = {inst.id: inst for inst in instances if getattr(inst, "id", None)}

    value = (instance or "").strip()
    if not value:
        return {
            "success": False,
            "error": "Instance identifier is required. "
                     "Use mcpforunity://instances to copy a Name@hash or provide a hash prefix."
        }
    resolved = None
    if "@" in value:
        resolved = ids.get(value)
        if resolved is None:
            return {
                "success": False,
                "error": f"Instance '{value}' not found. "
                "Use mcpforunity://instances to copy an exact Name@hash."
            }
    else:
        lookup = value.lower()
        matches = []
        for inst in instances:
            if not getattr(inst, "id", None):
                continue
            inst_hash = getattr(inst, "hash", "")
            if inst_hash and inst_hash.lower().startswith(lookup):
                matches.append(inst)
        if not matches:
            try:
                named = target.pick(value, instances)
            except ValueError as several:
                return {"success": False, "error": str(several)}
            matches = [named] if named else []
        if not matches:
            return {
                "success": False,
                "error": f"'{value}' is no hash, product name or folder of any running Unity editors. "
                "Use mcpforunity://instances to confirm the available hashes."
            }
        if len(matches) > 1:
            matching_ids = ", ".join(
                inst.id for inst in matches if getattr(inst, "id", None)
            ) or "multiple instances"
            return {
                "success": False,
                "error": f"Instance hash '{value}' is ambiguous ({matching_ids}). "
                "Provide the full Name@hash from mcpforunity://instances."
            }
        resolved = matches[0]

    if resolved is None:
        # Should be unreachable due to logic above, but satisfies static analysis
        return {
            "success": False,
            "error": "Internal error: Instance resolution failed."
        }

    return await _choose(ctx, resolved, switch, instances)


async def _choose(ctx: Context, chosen: Any, switch: bool, instances: list) -> dict[str, Any]:
    middleware = get_unity_instance_middleware()
    bound = await middleware.get_bound_instance(ctx)
    if bound and bound != chosen.id:
        return {"success": False, "error": f"This client's configuration ties it to {bound}; {chosen.id} is refused."}

    current = await middleware.get_active_instance(ctx)
    if current and current != chosen.id and not switch:
        # Told to switch, two agents on one connection would undo each other's choice all day.
        both_open = any(inst.id == current for inst in instances)
        return {
            "success": False,
            "error": f"This connection already works on {current}, chosen by you or by another agent sharing it. "
                     f"Pass unity_instance='{chosen.id}' on each call: it reaches {chosen.id} and leaves that choice alone."
                     + ("" if both_open else f" {current} is not open any more: switch=true moves the connection."),
            "data": {"instance": current, "requested": chosen.id},
        }

    await middleware.set_active_instance(ctx, chosen.id)
    return {
        "success": True,
        "message": f"Active instance set to {chosen.id}"
                   + (f" for every agent on this connection. Several projects are open: pass unity_instance='{chosen.id}' on each call to be sure."
                      if len(instances) > 1 else ""),
        "data": {
            "instance": chosen.id,
            "product": target.product_name(getattr(chosen, "path", None)),
            "path": getattr(chosen, "path", None),
            "session_id": getattr(ctx, "session_id", None),
        },
    }
