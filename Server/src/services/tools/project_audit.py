from typing import Annotated, Any, Literal, Optional

from fastmcp import Context
from mcp.types import ToolAnnotations

from services.registry import mcp_for_unity_tool
from services.tools import get_unity_instance_from_context
from transport.unity_transport import send_with_unity_instance
from transport.legacy.unity_connection import async_send_command_with_retry


@mcp_for_unity_tool(
    group="profiling",
    description=(
        "Unity's Project Auditor (Unity 6000.6 and later): problems in the code, settings and assets, grouped by rule with file "
        "and line, and what is new since the audit before.\n\n"
        "- run: audit the project, or some subjects of it. A long audit answers that it still runs: call status, which waits\n"
        "- status: the result of the last audit, by rule\n"
        "- issues: every place of a rule (rule, only_new; paged)"
    ),
    annotations=ToolAnnotations(
        title="Project Audit",
        destructiveHint=False,
        readOnlyHint=False,
    ),
)
async def project_audit(
    ctx: Context,
    action: Annotated[Literal["run", "status", "issues"], "What to do."],
    subjects: Annotated[Optional[list[Literal["code", "settings", "assets", "scenes"]]], "What run looks at (default all)."] = None,
    areas: Annotated[Optional[list[str]], "Keep issues of these areas: CPU, GPU, Memory, BuildSize, BuildTime, LoadTime, IterationTime, Quality, Support, Requirement."] = None,
    rule: Annotated[Optional[str], "Rule id for issues, such as PAC2001."] = None,
    path: Annotated[Optional[str], "Keep issues whose file contains this."] = None,
    only_new: Annotated[Optional[bool], "Only issues the audit before did not have."] = None,
    include_packages: Annotated[Optional[bool], "Also issues inside packages (default false)."] = None,
    top: Annotated[Optional[int], "How many rules to list (default 20)."] = None,
    page_size: Annotated[Optional[int], "Page size of issues (default 50)."] = None,
    cursor: Annotated[Optional[int], "Where issues goes on: the answer's next_cursor."] = None,
) -> dict[str, Any]:
    params = {
        key: value for key, value in {
            "action": action,
            "subjects": subjects,
            "areas": areas,
            "rule": rule,
            "path": path,
            "only_new": only_new,
            "include_packages": include_packages,
            "top": top,
            "page_size": page_size,
            "cursor": cursor,
        }.items() if value is not None
    }
    unity_instance = await get_unity_instance_from_context(ctx)
    result = await send_with_unity_instance(
        async_send_command_with_retry, unity_instance, "project_audit", params
    )
    return result if isinstance(result, dict) else {"success": False, "message": str(result)}
