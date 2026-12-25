from typing import Annotated, Any, Literal, Optional

from fastmcp import Context
from mcp.types import ToolAnnotations

from services.registry import mcp_for_unity_tool
from services.tools import get_unity_instance_from_context
from transport.unity_transport import send_with_unity_instance
from transport.legacy.unity_connection import async_send_command_with_retry


@mcp_for_unity_tool(
    group="ui",
    description=(
        "UI Toolkit's debugger on the live game (or an editor window): why an element looks as it does, why it does not "
        "receive a press, how the layout is made. Changes no file.\n\n"
        "- why_no_press: what stops a press from reaching an element: something in front, disabled, ignored, no size, off screen\n"
        "- inspect: its layout, resolved styles, and the rules that set them with file and line, the winner first (property, all)\n"
        "- tree: the live elements, one per line (selector, depth; paged)\n"
        "- layout: what overlaps, is written over another text, goes past its parent or has no size; view draws the boxes over the "
        "game (wireframe, levels, kinds, spacing, overlaps)\n"
        "- isolate: only the selected parts stay visible, where they stand\n"
        "- try_style: set styles on the live element to see the effect (styles); revert_styles puts everything back, views and isolated parts too\n"
        "- panels: the game's live panels"
    ),
    annotations=ToolAnnotations(
        title="Debug UI",
        destructiveHint=False,
        readOnlyHint=False,
    ),
)
async def debug_ui(
    ctx: Context,
    action: Annotated[Literal["panels", "tree", "inspect", "why_no_press", "layout", "isolate", "try_style", "revert_styles"], "What to do."],
    selector: Annotated[Optional[str], "Which element: #name, .class or Type, one inside another, such as '.shop Button#buy'."] = None,
    index: Annotated[Optional[int], "Which one when several match (default 0)."] = None,
    panel: Annotated[Optional[str], "Part of the panel's name (default all of the game's)."] = None,
    window: Annotated[Optional[str], "Title of an open editor window to look in instead of the game."] = None,
    property: Annotated[Optional[str], "Only styles whose name starts with this, such as margin."] = None,
    all: Annotated[Optional[bool], "Every resolved style instead of the main ones."] = None,
    view: Annotated[Optional[Literal["wireframe", "levels", "kinds", "spacing", "overlaps"]], "What layout draws over the game (default nothing, only the list)."] = None,
    styles: Annotated[Optional[dict[str, str]], "USS properties to try, such as {\"width\": \"50%\"}."] = None,
    x: Annotated[Optional[float], "Where to press, in the panel's coordinates (default the element's middle)."] = None,
    y: Annotated[Optional[float], "Where to press, in the panel's coordinates."] = None,
    depth: Annotated[Optional[int], "How many levels tree goes down (default 8)."] = None,
    page_size: Annotated[Optional[int], "Lines of tree per page (default 80)."] = None,
    cursor: Annotated[Optional[int], "Where tree goes on: the answer's next_cursor."] = None,
) -> dict[str, Any]:
    params = {
        key: value for key, value in {
            "action": action,
            "selector": selector,
            "index": index,
            "panel": panel,
            "window": window,
            "property": property,
            "all": all,
            "view": view,
            "styles": styles,
            "x": x,
            "y": y,
            "depth": depth,
            "page_size": page_size,
            "cursor": cursor,
        }.items() if value is not None
    }
    unity_instance = await get_unity_instance_from_context(ctx)
    result = await send_with_unity_instance(
        async_send_command_with_retry, unity_instance, "debug_ui", params
    )
    return result if isinstance(result, dict) else {"success": False, "message": str(result)}
