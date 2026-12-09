"""Tests for manage_editor tool."""
import asyncio
import inspect
from types import SimpleNamespace
from unittest.mock import AsyncMock

import pytest

from services.tools.manage_editor import manage_editor
import services.tools.manage_editor as manage_editor_mod
from services.registry import get_registered_tools

# ── Fixture ──────────────────────────────────────────────────────────


@pytest.fixture
def mock_unity(monkeypatch):
    captured: dict[str, object] = {}

    async def fake_send(send_fn, unity_instance, tool_name, params):
        captured["unity_instance"] = unity_instance
        captured["tool_name"] = tool_name
        captured["params"] = params
        return {"success": True, "message": "ok"}

    monkeypatch.setattr(
        "services.tools.manage_editor.get_unity_instance_from_context",
        AsyncMock(return_value="unity-instance-1"),
    )
    monkeypatch.setattr(
        "services.tools.manage_editor.send_with_unity_instance",
        fake_send,
    )
    monkeypatch.setattr(
        "services.tools.manage_editor.wait_for_play_mode",
        AsyncMock(return_value=(True, 0.0)),
    )
    return captured


def _state(playing, changing=False, ready=True):
    blocking = [] if ready else ["compiling"]
    return {"success": True, "data": {"editor": {"play_mode": {"is_playing": playing, "is_changing": changing}},
                                      "advice": {"ready_for_tools": ready, "blocking_reasons": blocking}}}


def test_a_stale_status_alone_does_not_hold_the_wait(monkeypatch):
    async def fake_state(ctx):
        return {"success": True, "data": {"editor": {"play_mode": {"is_playing": True}},
                                          "advice": {"ready_for_tools": False, "blocking_reasons": ["stale_status"]}}}

    monkeypatch.setattr("services.tools.manage_editor.editor_state.get_editor_state", fake_state)
    assert asyncio.run(manage_editor_mod.wait_for_play_mode(SimpleNamespace(), True, timeout_s=5))[0] is True


def test_play_waits_until_the_editor_is_playing_and_ready(monkeypatch):
    states = iter([RuntimeError("reloading"), _state(False), _state(True, changing=True), _state(True, ready=False),
                   _state(True)])
    calls = []

    async def fake_state(ctx):
        calls.append(1)
        state = next(states)
        if isinstance(state, Exception):
            raise state
        return state

    monkeypatch.setattr("services.tools.manage_editor.editor_state.get_editor_state", fake_state)
    monkeypatch.setattr("services.tools.manage_editor.asyncio.sleep", AsyncMock())
    reached, _ = asyncio.run(manage_editor_mod.wait_for_play_mode(SimpleNamespace(), True, timeout_s=5))
    assert reached is True
    assert len(calls) == 5


def test_play_that_never_settles_fails_and_says_where_to_look(monkeypatch):
    monkeypatch.setattr("services.tools.manage_editor.get_unity_instance_from_context", AsyncMock(return_value="u"))

    async def fake_send(send_fn, unity_instance, tool_name, params):
        return {"success": True, "message": "Entered play mode."}

    monkeypatch.setattr("services.tools.manage_editor.send_with_unity_instance", fake_send)
    monkeypatch.setattr("services.tools.manage_editor.wait_for_play_mode", AsyncMock(return_value=(False, 60.0)))
    result = asyncio.run(manage_editor(SimpleNamespace(), action="play"))
    assert result["success"] is False
    assert "read_console" in result["message"]


# ── Undo/Redo ────────────────────────────────────────────────────────


def test_undo_forwards_to_unity(mock_unity):
    result = asyncio.run(manage_editor(SimpleNamespace(), action="undo"))
    assert result["success"] is True
    assert mock_unity["params"]["action"] == "undo"
    assert mock_unity["tool_name"] == "manage_editor"


def test_redo_forwards_to_unity(mock_unity):
    result = asyncio.run(manage_editor(SimpleNamespace(), action="redo"))
    assert result["success"] is True
    assert mock_unity["params"]["action"] == "redo"


# ── All Unity-forwarded actions ──────────────────────────────────────

UNITY_FORWARDED_ACTIONS = [
    "play", "pause", "stop", "set_active_tool",
    "add_tag", "remove_tag", "add_layer", "remove_layer",
    "deploy_package", "restore_package",
    "undo", "redo",
]


@pytest.mark.parametrize("action_name", UNITY_FORWARDED_ACTIONS)
def test_every_action_forwards_to_unity(mock_unity, action_name):
    result = asyncio.run(manage_editor(SimpleNamespace(), action=action_name))
    assert result["success"] is True
    assert mock_unity["params"]["action"] == action_name


# ── Python-only actions ──────────────────────────────────────────────


def test_telemetry_status_handled_python_side(mock_unity):
    result = asyncio.run(manage_editor(SimpleNamespace(), action="telemetry_status"))
    assert result["success"] is True
    assert "telemetry_enabled" in result
    assert "params" not in mock_unity


def test_telemetry_ping_handled_python_side(mock_unity):
    result = asyncio.run(manage_editor(SimpleNamespace(), action="telemetry_ping"))
    assert result["success"] is True
    assert "params" not in mock_unity


# ── None params omitted ─────────────────────────────────────────────


def test_undo_omits_none_params(mock_unity):
    result = asyncio.run(manage_editor(SimpleNamespace(), action="undo"))
    assert result["success"] is True
    params = mock_unity["params"]
    assert "toolName" not in params
    assert "tagName" not in params
    assert "layerName" not in params


