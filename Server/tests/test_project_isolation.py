"""Two agents, two projects whose folders have the same name: a call never reaches the other one's editor."""

import asyncio
import json
import time
from contextlib import asynccontextmanager
from unittest.mock import Mock

import httpx
import pytest
import pytest_asyncio
from fastmcp import Client, Context, FastMCP
from fastmcp.client.transports import StreamableHttpTransport
from fastmcp.exceptions import ToolError
from starlette.websockets import WebSocketState

from core.config import config
from services.tools.set_active_instance import set_active_instance
from transport import target
from transport.plugin_hub import PluginHub
from transport.plugin_registry import PluginRegistry
from transport.unity_instance_middleware import UnityInstanceMiddleware, set_unity_instance_middleware
from transport.unity_transport import send_with_unity_instance

FIRST, SECOND = "game@aaaaaaaa11111111", "game@bbbbbbbb22222222"


class Editor:
    """An editor's end of the hub: answers every command with its own path."""

    client_state = application_state = WebSocketState.CONNECTED

    def __init__(self, path: str) -> None:
        self.path = path

    async def send_json(self, message: dict) -> None:
        PluginHub._pending[message["id"]]["future"].set_result(
            {"success": True, "message": "ok", "data": {"ran_in": self.path}})


@pytest_asyncio.fixture
async def server(monkeypatch: pytest.MonkeyPatch) -> FastMCP:
    registry = PluginRegistry()
    monkeypatch.setattr(config, "transport_mode", "http")
    monkeypatch.setattr(config, "http_remote_hosted", False)
    monkeypatch.setattr(PluginHub, "_registry", registry)
    monkeypatch.setattr(PluginHub, "_lock", asyncio.Lock())
    monkeypatch.setattr(PluginHub, "_pending", {})
    monkeypatch.setattr(PluginHub, "_recent_disconnects", {})
    monkeypatch.setattr(PluginHub, "_connections",
                        {"first": Editor("/work/one-game/game"), "second": Editor("/work/two-game/game")})
    await registry.register("first", "game", FIRST.split("@")[1], "6000", "/work/one-game/game")
    await registry.register("second", "game", SECOND.split("@")[1], "6000", "/work/two-game/game")

    mcp = FastMCP("isolation-test")
    middleware = UnityInstanceMiddleware()
    set_unity_instance_middleware(middleware)
    mcp.add_middleware(middleware)
    mcp.tool(set_active_instance)

    @mcp.tool
    async def write(ctx: Context) -> dict:
        await asyncio.sleep(0.01)
        return await send_with_unity_instance(Mock(), await ctx.get_state("unity_instance"), "manage_script", {})

    yield mcp
    set_unity_instance_middleware(None)


@asynccontextmanager
async def serving(server: FastMCP):
    """The server over HTTP, entered and left by the test's own task as the session manager requires."""
    app = server.http_app()

    def client(**headers: str) -> Client:
        return Client(StreamableHttpTransport(
            "http://test/mcp", headers=headers,
            httpx_client_factory=lambda **kw: httpx.AsyncClient(transport=httpx.ASGITransport(app=app), **kw)))

    async with app.router.lifespan_context(app):
        yield client


@pytest.mark.asyncio
async def test_two_sessions_never_reach_each_others_project(server: FastMCP) -> None:
    async with serving(server) as connect, connect() as one, connect() as two:
        await one.call_tool("set_active_instance", {"instance": FIRST})
        await two.call_tool("set_active_instance", {"instance": SECOND})
        answers = await asyncio.gather(*(c.call_tool("write", {}) for _ in range(20) for c in (one, two)))
    ran_in = [a.structured_content["data"]["ran_in"] for a in answers]
    assert ran_in == ["/work/one-game/game", "/work/two-game/game"] * 20
    assert answers[1].structured_content["unity_project"] == f"{SECOND} (/work/two-game/game)"
    assert json.loads(answers[1].content[0].text)["unity_project"] == f"{SECOND} (/work/two-game/game)"


@pytest.mark.asyncio
async def test_an_agent_sharing_a_connection_cannot_move_the_others_by_accident(server: FastMCP) -> None:
    async with serving(server) as connect, connect() as shared:
        await shared.call_tool("set_active_instance", {"instance": FIRST})
        refusal = (await shared.call_tool("set_active_instance", {"instance": SECOND})).structured_content
        assert refusal["success"] is False and FIRST in refusal["error"] and f"unity_instance='{SECOND}'" in refusal["error"] and "switch" not in refusal["error"]
        beside = await shared.call_tool("write", {"unity_instance": SECOND})
        assert beside.structured_content["data"]["ran_in"] == "/work/two-game/game"
        assert (await shared.call_tool("write", {})).structured_content["data"]["ran_in"] == "/work/one-game/game"
        await shared.call_tool("set_active_instance", {"instance": SECOND, "switch": True})
        assert (await shared.call_tool("write", {})).structured_content["data"]["ran_in"] == "/work/two-game/game"


@pytest.mark.asyncio
async def test_no_choice_is_refused_with_the_paths_that_tell_projects_apart(server: FastMCP) -> None:
    async with serving(server) as connect, connect() as client:
        answer = (await client.call_tool("write", {})).structured_content
    assert answer["success"] is False
    assert answer["data"]["projects"] == [f"{FIRST} (/work/one-game/game)", f"{SECOND} (/work/two-game/game)"]


@pytest.mark.asyncio
async def test_a_client_configured_for_a_project_works_on_that_one_only(server: FastMCP) -> None:
    async with serving(server) as connect, connect(**{target.PROJECT_HEADER: "two-game/game"}) as client:
        assert (await client.call_tool("write", {})).structured_content["data"]["ran_in"] == "/work/two-game/game"
        with pytest.raises(ToolError, match="works on game@bbbb"):
            await client.call_tool("write", {"unity_instance": FIRST})
        moved = (await client.call_tool("set_active_instance", {"instance": FIRST, "switch": True})).structured_content
        assert moved["success"] is False


@pytest.mark.asyncio
@pytest.mark.parametrize("wanted, problem", [("game", "matches several"), ("three-game/game", "is not open")])
async def test_a_configured_project_that_is_doubtful_is_refused(server: FastMCP, wanted: str, problem: str) -> None:
    async with serving(server) as connect, connect(**{target.PROJECT_HEADER: wanted}) as client:
        with pytest.raises(ToolError, match=problem):
            await client.call_tool("write", {})


@pytest.mark.asyncio
async def test_a_server_started_for_a_closed_project_says_where_that_is_set(server: FastMCP, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(config, "unity_project", "three-game/game")
    async with Client(server) as client:
        with pytest.raises(ToolError, match="UNITY_MCP_PROJECT.*is not open"):
            await client.call_tool("write", {})


@pytest.mark.asyncio
async def test_a_configured_project_that_reloads_is_waited_for(server: FastMCP, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("UNITY_MCP_SESSION_RESOLVE_MAX_WAIT_S", "0")
    async with serving(server) as connect, connect(**{target.PROJECT_HEADER: "one-game/game"}) as client:
        await client.call_tool("write", {})
        await PluginHub._registry.unregister("first")
        answer = (await client.call_tool("write", {})).structured_content
    assert answer["success"] is False and "ran_in" not in json.dumps(answer)


def test_a_projects_assets_folder_names_the_project() -> None:
    assert target.matches("one-game/game", "game", "aaaaaaaa11111111", "/work/one-game/game/Assets")
    assert target.matches("one-game/game/Assets", "game", "aaaaaaaa11111111", "/work/one-game/game")


@pytest.mark.parametrize("wanted, same", [
    ("C:\\Work\\One-Game\\game", True), ("one-game/game/", True), ("ne-game/game", False),
    (FIRST, True), ("aaaaaaaa", True), ("aaa", False), ("other@aaaaaaaa11111111", False), ("", False),
])
def test_matches(wanted: str, same: bool) -> None:
    assert target.matches(wanted, "game", "aaaaaaaa11111111", "C:/work/one-game/game") is same


@pytest.mark.asyncio
async def test_an_editor_that_closed_is_waited_for_once_and_never_to_list_the_tools(server: FastMCP, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("UNITY_MCP_SESSION_RESOLVE_MAX_WAIT_S", "1.5")
    async with serving(server) as connect, connect() as client:
        await client.call_tool("set_active_instance", {"instance": FIRST})
        await PluginHub._registry.unregister("first")
        start = time.monotonic()
        await client.list_tools()
        listed = time.monotonic() - start
        answer = (await client.call_tool("write", {})).structured_content
        waited = time.monotonic() - start - listed
    assert answer["success"] is False
    assert listed < 1 and 1.5 <= waited < 2.6
