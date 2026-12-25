from typing import Annotated, Any, Literal, Optional

from fastmcp import Context
from mcp.types import ToolAnnotations

from services.registry import mcp_for_unity_tool
from services.tools import get_unity_instance_from_context
from transport.unity_transport import send_with_unity_instance
from transport.legacy.unity_connection import async_send_command_with_retry


# A build takes a while to open; the editor waits for it.
CONNECT_SECONDS = 60


@mcp_for_unity_tool(
    group="profiling",
    description=(
        "Debugs the game outside the editor: a development build on this computer, on a phone, or on the network. Once "
        "connected, manage_profiler reads that game (analyze_frames, memory_analyze, frame_debugger_analyze).\n\n"
        "- list: the development builds that answer\n"
        "- connect: attach to one (player, or address for an IP); needed only when it was not started here\n"
        "- start: run a build made for this computer and connect to it (path)\n"
        "- log: what the build writes, exceptions included (problems_only, filter_text, after, count, clear); source=file reads "
        "the log the last run left on this computer, after a crash\n"
        "- status, disconnect\n"
        "- stop: close the build started here, never another one\n\n"
        "Breakpoints are not possible from here: they need a debugger such as an IDE attached to the build."
    ),
    annotations=ToolAnnotations(
        title="Debug Player",
        destructiveHint=False,
        readOnlyHint=False,
    ),
)
async def debug_player(
    ctx: Context,
    action: Annotated[Literal["list", "connect", "disconnect", "status", "log", "start", "stop"], "What to do."],
    player: Annotated[Optional[str], "Player number from list, or part of its name."] = None,
    address: Annotated[Optional[str], "IP address of a player that list does not show."] = None,
    path: Annotated[Optional[str], "Build to start: the executable, or the .app on macOS."] = None,
    source: Annotated[Optional[Literal["live", "file"]], "Where log reads: the connected player (default), or the log file on this computer."] = None,
    problems_only: Annotated[Optional[bool], "Only errors, exceptions and failed assertions."] = None,
    filter_text: Annotated[Optional[str], "Only lines containing this."] = None,
    after: Annotated[Optional[int], "Only lines after this number, to read on from the last look."] = None,
    count: Annotated[Optional[int], "At most this many lines, the last ones (default 50)."] = None,
    clear: Annotated[Optional[bool], "Forget the lines once read."] = None,
) -> dict[str, Any]:
    params = {
        key: value for key, value in {
            "action": action,
            "player": player,
            "address": address,
            "path": path,
            "source": source,
            "problems_only": problems_only,
            "filter_text": filter_text,
            "after": after,
            "count": count,
            "clear": clear,
        }.items() if value is not None
    }
    unity_instance = await get_unity_instance_from_context(ctx)
    if action in ("start", "connect"):
        params["timeout_seconds"] = CONNECT_SECONDS
    result = await send_with_unity_instance(
        async_send_command_with_retry, unity_instance, "debug_player", params
    )
    return result if isinstance(result, dict) else {"success": False, "message": str(result)}
