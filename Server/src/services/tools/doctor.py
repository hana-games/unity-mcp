import asyncio
from typing import Any

from fastmcp import Context
from mcp.types import ToolAnnotations

from core.config import config
from core.telemetry import get_package_version
from services import doctor as report
from services.custom_tool_service import CustomToolService, get_user_id_from_context
from services.registry import get_group_tool_names, mcp_for_unity_tool
from transport.plugin_hub import PluginHub
from transport.unity_instance_middleware import get_unity_instance_middleware


@mcp_for_unity_tool(
    unity_target=None,
    group=None,
    description=(
        "Says whether the server and the Unity editors are fine, and if not, why and what to do next. Call it when a "
        "command fails or no editor answers: it needs no editor. Finds an editor that closed, crashed, reloads, waits on a "
        "dialog or lost its port, a package and a server of two releases, and custom tools that were refused. Reads only."
    ),
    annotations=ToolAnnotations(
        title="Doctor",
        readOnlyHint=True,
        destructiveHint=False,
        idempotentHint=True,
        openWorldHint=False,
    ),
)
async def doctor(ctx: Context) -> dict[str, Any]:
    user_id = await get_user_id_from_context(ctx)
    sessions = [s.model_dump() for s in (await PluginHub.get_sessions(user_id=user_id)).sessions.values()]

    found = []
    try:
        await get_unity_instance_middleware().get_bound_instance(ctx)
    except ValueError as exc:
        found.append(report.problem("project-not-open", "error", str(exc), "",
                                    "Open that project in Unity, or correct the project named in the client's configuration."))

    try:
        refused = CustomToolService.get_instance().refused_tools()
    except RuntimeError:
        refused = []
    if config.http_remote_hosted:  # another tenant's tools are not told
        own = {session["hash"].lower() for session in sessions}
        refused = [tool for tool in refused if tool["project"].lower() in own]

    visible = {tool.name for tool in await ctx.fastmcp.list_tools(run_middleware=False)}
    groups = get_group_tool_names()
    off = {group: f"off; its tools ({', '.join(groups[group])}) show after manage_tools(action='activate', group='{group}')"
           for group in ("profiling", "ui") if not visible.intersection(groups[group])}

    return await asyncio.to_thread(
        report.examine, get_package_version(), (config.transport_mode or "stdio").lower(), sessions, refused,
        found=found, facts={f"group_{group}": text for group, text in off.items()})
