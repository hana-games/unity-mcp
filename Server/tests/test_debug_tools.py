"""What the debugging tools promise an agent: Unity knows every action offered, a picture arrives as a picture, and the
command line sends the same call as the tool."""
import json
import re
from pathlib import Path
from types import SimpleNamespace
from typing import get_args, get_type_hints
from unittest.mock import AsyncMock

import pytest
from click.testing import CliRunner

import cli.commands.debug as debug_cli
import services.tools.debug_player as debug_player
import services.tools.debug_ui as debug_ui
import services.tools.manage_profiler as manage_profiler
import services.tools.project_audit as project_audit

UNITY = Path(__file__).resolve().parents[2] / "MCPForUnity" / "Editor" / "Tools"
SOURCES = {
    "manage_profiler": UNITY / "Profiler" / "ManageProfiler.cs",
    "debug_player": UNITY / "Player" / "DebugPlayer.cs",
    "debug_ui": UNITY / "UiDebug" / "DebugUi.cs",
    "project_audit": UNITY / "Audit" / "ProjectAudit.cs",
}


def offered(tool) -> set[str]:
    return set(get_args(get_type_hints(tool)["action"]))


ACTIONS = {
    "manage_profiler": set(manage_profiler.ALL_ACTIONS),
    "debug_player": offered(debug_player.debug_player),
    "debug_ui": offered(debug_ui.debug_ui),
    "project_audit": offered(project_audit.project_audit),
}


@pytest.mark.parametrize("tool", SOURCES)
def test_unity_handles_every_action_the_tool_offers(tool):
    source = SOURCES[tool].read_text(encoding="utf-8")
    handled = set(re.findall(r'(?:case |action [!=]= )"(\w+)"', source))
    assert ACTIONS[tool] <= handled


@pytest.fixture
def unity(monkeypatch):
    calls = []

    async def send(_send, instance, tool, params):
        calls.append((instance, tool, params))
        return {"success": True, "message": "ok", "data": {"index": 3, "imageBase64": "aGk="}}

    for module in (manage_profiler, debug_player, debug_ui, project_audit):
        monkeypatch.setattr(module, "get_unity_instance_from_context", AsyncMock(return_value="Game@abc"))
        monkeypatch.setattr(module, "send_with_unity_instance", send)
    return calls


@pytest.mark.asyncio
async def test_the_picture_of_an_event_is_an_image_not_text(unity):
    result = await manage_profiler.manage_profiler(SimpleNamespace(), action="frame_debugger_get_event", index=3)
    assert [block.type for block in result.content] == ["text", "image"]
    assert "aGk=" not in result.content[0].text


@pytest.mark.asyncio
@pytest.mark.parametrize("tool, call, expected", [
    (debug_player.debug_player, {"action": "log", "problems_only": True, "after": 0}, {"action": "log", "problems_only": True, "after": 0}),
    (debug_ui.debug_ui, {"action": "why_no_press", "selector": "#play", "x": 0.0}, {"action": "why_no_press", "selector": "#play", "x": 0.0}),
    (project_audit.project_audit, {"action": "issues", "only_new": False}, {"action": "issues", "only_new": False}),
])
async def test_only_what_was_said_is_sent_zero_and_false_included(unity, tool, call, expected):
    await tool(SimpleNamespace(), **call)
    assert unity == [("Game@abc", tool.__name__, expected)]


@pytest.mark.parametrize("command", ["frames", "memory", "draws", "player", "ui", "audit"])
def test_the_command_line_offers_only_actions_the_tool_has(command):
    choice = next(p for p in debug_cli.debug.commands[command].params if p.name == "action").type
    owner = {"player": "debug_player", "ui": "debug_ui", "audit": "project_audit"}.get(command, "manage_profiler")
    assert set(choice.choices) <= ACTIONS[owner]


def test_the_command_line_reads_values_as_what_they_are(monkeypatch):
    sent = {}
    monkeypatch.setattr(debug_cli, "run_command", lambda tool, params, config: sent.update(tool=tool, params=params) or {"success": True})
    result = CliRunner().invoke(debug_cli.debug, ["ui", "try_style", "selector=#play", 'styles={"width":"50%"}', "index=1"])
    assert result.exit_code == 0, result.output
    assert sent == {"tool": "debug_ui", "params": {"action": "try_style", "selector": "#play", "styles": json.loads('{"width":"50%"}'), "index": 1}}


def test_the_command_line_refuses_a_value_without_a_name():
    assert CliRunner().invoke(debug_cli.debug, ["frames", "analyze_frames", "120"]).exit_code != 0
