"""Agents of two projects on one stdio connection, as a desktop client shares it: each call is answered by its own editor."""
from __future__ import annotations

import asyncio
import json
import socket
import struct
import sys
import threading
from contextlib import asynccontextmanager
from datetime import datetime, timezone
from pathlib import Path

import pytest
from fastmcp import Client
from fastmcp.client.transports import StdioTransport
from fastmcp.exceptions import ToolError

MAIN = Path(__file__).parents[2] / "src" / "main.py"
PACKAGE_TOOL = {"name": "package_tool", "group": "core", "enabled": True, "is_built_in": False, "description": "Of another package.",
                "parameters": [{"name": "action", "type": "string", "required": True}]}


class Editor:
    """An open editor: listed by its status file, it answers every command with its own path."""

    def __init__(self, folder: Path, path: str, project_hash: str):
        self.path, self.id = path, f"{path.rsplit('/', 1)[1]}@{project_hash}"
        self.server = socket.create_server(("127.0.0.1", 0))
        (folder / f"unity-mcp-status-{project_hash}.json").write_text(json.dumps({
            "unity_port": self.server.getsockname()[1], "project_path": f"{path}/Assets", "reloading": False,
            "last_heartbeat": datetime.now(timezone.utc).isoformat()}))
        threading.Thread(target=self._accept, daemon=True).start()

    def _accept(self):
        while True:
            try:
                client, _ = self.server.accept()
            except OSError:
                return
            threading.Thread(target=self._serve, args=(client,), daemon=True).start()

    def _serve(self, client):
        with client, client.makefile("rb") as sent:
            try:
                client.sendall(b"WELCOME UNITY-MCP 1 FRAMING=1\n")
                while header := sent.read(8):
                    data = json.dumps(self._answer(sent.read(struct.unpack(">Q", header)[0])), separators=(",", ":")).encode()
                    client.sendall(struct.pack(">Q", len(data)) + data)
            except OSError:
                return

    def _answer(self, body: bytes) -> dict:
        if body == b"ping":
            return {"status": "success", "result": {"message": "pong"}}
        tools = [PACKAGE_TOOL, {"name": "execute_menu_item", "enabled": True, "is_built_in": True}] if json.loads(body)["type"] == "get_tool_states" else None
        return {"status": "success", "result": {"success": True, "message": "ok", "data": {"tools": tools} if tools else {"ran_in": self.path, "projectRoot": self.path}}}


@pytest.fixture
def editors(tmp_path):
    opened = [Editor(tmp_path, "/work/one-game/game", "aaaaaaaa11111111"), Editor(tmp_path, "/work/two-game/game", "bbbbbbbb22222222")]
    yield opened
    for editor in opened:
        editor.server.close()


@asynccontextmanager
async def connection(folder: Path, **env: str):
    """The real server in its own process, spoken to over stdio."""
    transport = StdioTransport(sys.executable, [str(MAIN), "--transport", "stdio"], env={
        "UNITY_MCP_STATUS_DIR": str(folder), "UNITY_MCP_DISABLE_TELEMETRY": "1", **env}, keep_alive=False)
    async with Client(transport, init_timeout=60) as client:
        yield client


async def listed(client: Client, name: str):
    """The tool as the client sees it; a package's tools are listed once its editor has told them."""
    for _ in range(100):
        tools = {tool.name: tool for tool in await client.list_tools()}
        if name in tools:
            return tools
        await asyncio.sleep(0.1)
    raise AssertionError(f"{name} is not listed")


@pytest.mark.asyncio
async def test_two_agents_on_one_connection_each_reach_their_own_project(editors, tmp_path) -> None:
    one, two = editors
    async with connection(tmp_path) as shared:
        tools = await listed(shared, "package_tool")
        assert [name for name, tool in tools.items() if "unity_instance" not in tool.inputSchema["properties"]] == ["set_active_instance"]

        async def agent(editor: Editor) -> list[str]:
            ran_in = []
            for turn in range(10):
                name, arguments = [("execute_menu_item", {"menu_path": "Tools/Check"}), ("package_tool", {"action": "status"})][turn % 2]
                answer = (await shared.call_tool(name, {**arguments, "unity_instance": editor.id})).structured_content
                assert answer["unity_project"].startswith(editor.id)
                ran_in.append(answer["data"]["ran_in"])
            return ran_in

        assert await asyncio.gather(agent(one), agent(two)) == [[one.path] * 10, [two.path] * 10]

        # The choice they share: made once, it is not fought over, and it moves no call that names its project.
        chosen = (await shared.call_tool("set_active_instance", {"instance": one.id})).structured_content
        assert chosen["success"] and "on each call" in chosen["message"]
        refused = (await shared.call_tool("set_active_instance", {"instance": two.id})).structured_content
        assert refused["success"] is False and f"unity_instance='{two.id}'" in refused["error"] and "switch" not in refused["error"]
        assert await asyncio.gather(agent(one), agent(two)) == [[one.path] * 10, [two.path] * 10]

        read = await asyncio.gather(*(shared.read_resource(f"mcpforunity://project/info?unity_instance={e.id}") for e in (one, two)))
        assert [editor.path in contents[0].text for editor, contents in zip((one, two), read)] == [True, True]


@pytest.mark.asyncio
async def test_a_server_started_for_one_project_reaches_no_other(editors, tmp_path) -> None:
    one, two = editors
    async with connection(tmp_path, UNITY_MCP_PROJECT="two-game/game") as client:
        await listed(client, "package_tool")
        answer = (await client.call_tool("execute_menu_item", {"menu_path": "Tools/Check"})).structured_content
        assert answer["data"]["ran_in"] == two.path
        with pytest.raises(ToolError, match="works on game@bbbb"):
            await client.call_tool("execute_menu_item", {"menu_path": "Tools/Check", "unity_instance": one.id})
        moved = (await client.call_tool("set_active_instance", {"instance": one.id, "switch": True})).structured_content
        assert moved["success"] is False

