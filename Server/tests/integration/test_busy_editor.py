"""An editor that is busy, not gone: it stays listed, its command runs once, and another project's state is never taken for its own."""
from __future__ import annotations

import asyncio
import json
import os
import socket
import struct
import threading
import time
from datetime import datetime, timezone

import pytest

import transport.legacy.unity_connection as uc
from core.config import config
from transport import plugin_hub
from transport.editor_dialog import EditorDialogOpen, waiting_dialog
from transport.legacy.port_discovery import PortDiscovery
from transport.legacy.unity_connection import UnityConnection


class Bridge:
    """The editor's side of the socket: answers each command as told, and counts how often it was asked."""

    def __init__(self, answer):
        self.answer, self.received = answer, []
        self.server = socket.create_server(("127.0.0.1", 0))
        self.port = self.server.getsockname()[1]
        threading.Thread(target=self._accept, daemon=True).start()

    def _accept(self):
        while True:
            try:
                client, _ = self.server.accept()
            except OSError:
                return
            threading.Thread(target=self._serve, args=(client,), daemon=True).start()

    def _serve(self, client):
        with client:
            try:
                client.sendall(b"WELCOME UNITY-MCP 1 FRAMING=1\n")
                while header := client.recv(8):
                    body = client.recv(struct.unpack(">Q", header)[0])
                    self.received.append(body)
                    reply = self.answer(len(self.received))
                    if reply is None:
                        return
                    data = json.dumps(reply, separators=(",", ":")).encode()
                    client.sendall(struct.pack(">Q", len(data)) + data)
            except OSError:
                return


@pytest.fixture
def bridge(monkeypatch, tmp_path):
    started = []

    def start(answer):
        made = Bridge(answer)
        started.append(made)
        monkeypatch.setattr(uc.stdio_port_registry, "get_port", lambda instance_id=None: made.port)
        monkeypatch.setattr(uc.stdio_port_registry, "get_instance", lambda instance_id: None)
        return made

    monkeypatch.setenv("UNITY_MCP_STATUS_DIR", str(tmp_path))
    yield start
    for made in started:
        made.server.close()


def status(folder, project_hash, port, **more):
    (folder / f"unity-mcp-status-{project_hash}.json").write_text(json.dumps({
        "unity_port": port, "project_path": "/work/Game/Assets", "reloading": False,
        "last_heartbeat": datetime.now(timezone.utc).isoformat(), **more}))


OK = {"status": "success", "result": {"success": True}}


def test_a_command_slower_than_a_second_after_a_lost_connection_runs_once_more_not_five_times(bridge):
    def answer(count):
        if count == 1:
            return None
        time.sleep(1.3)
        return OK

    editor = bridge(answer)
    assert UnityConnection(port=editor.port, instance_id="Game@aaaa1111").send_command("create_scene", {}) == {"success": True}
    assert len(editor.received) == 2


def test_a_command_unity_refused_is_not_sent_again(bridge):
    editor = bridge(lambda count: {"status": "error", "error": "no such scene"})
    with pytest.raises(Exception, match="no such scene"):
        UnityConnection(port=editor.port, instance_id="Game@aaaa1111").send_command("open_scene", {})
    assert len(editor.received) == 1


def test_a_command_with_no_answer_in_time_is_not_sent_again(bridge, monkeypatch):
    monkeypatch.setattr(config, "connection_timeout", 0.4)
    editor = bridge(lambda count: time.sleep(3))
    with pytest.raises(TimeoutError, match="may still be running"):
        UnityConnection(port=editor.port, instance_id="Game@aaaa1111").send_command("build", {})
    assert len(editor.received) == 1


def test_another_project_that_reloads_does_not_stop_this_one(bridge, tmp_path):
    editor = bridge(lambda count: OK)
    status(tmp_path, "bbbb2222", 1, reloading=True, reason="reloading")
    assert UnityConnection(port=editor.port, instance_id="Game@aaaa1111").send_command("ping_game", {}) == {"success": True}


def test_an_editor_too_busy_to_answer_the_ping_stays_listed(bridge, tmp_path):
    editor = bridge(lambda count: time.sleep(3))
    status(tmp_path, "aaaa1111", editor.port)
    assert [i.id for i in PortDiscovery.discover_all_unity_instances()] == ["Game@aaaa1111"]


def test_an_editor_that_left_its_port_is_not_listed(tmp_path, monkeypatch):
    monkeypatch.setenv("UNITY_MCP_STATUS_DIR", str(tmp_path))
    with socket.create_server(("127.0.0.1", 0)) as free:
        port = free.getsockname()[1]
    status(tmp_path, "aaaa1111", port)
    assert PortDiscovery.discover_all_unity_instances() == []


@pytest.mark.parametrize("port_taken", [False, True])
def test_an_editor_that_closed_is_never_replaced_by_another(tmp_path, monkeypatch, port_taken):
    """The other editor answers, and may even have taken the port the closed one left."""
    monkeypatch.setenv("UNITY_MCP_STATUS_DIR", str(tmp_path))
    monkeypatch.setattr(uc.time, "sleep", lambda _: None)
    other = Bridge(lambda count: {"status": "success", "result": {"message": "pong"}})
    old_port = other.port
    if not port_taken:
        with socket.create_server(("127.0.0.1", 0)) as free:
            old_port = free.getsockname()[1]
    status(tmp_path, "bbbb2222", other.port)
    with pytest.raises(ConnectionError, match="aaaa1111 is closed or restarting. The command was sent to no other editor.*bbbb2222"):
        UnityConnection(port=old_port, instance_id="Game@aaaa1111").send_command("delete_scene", {}, max_attempts=2)
    assert all(body == b"ping" for body in other.received)
    other.server.close()


def test_a_status_read_while_the_editor_rewrites_it_is_read_again(tmp_path):
    path = tmp_path / "unity-mcp-status-aaaa1111.json"
    path.write_text("")
    threading.Timer(0.07, lambda: path.write_text('{"unity_port": 6400}')).start()
    assert PortDiscovery.read_status(path) == {"unity_port": 6400}


def test_an_editor_too_busy_to_take_a_connection_stays_listed(tmp_path, monkeypatch):
    """Windows takes seconds to refuse a free port: only a port nobody holds means the editor is gone."""
    monkeypatch.setenv("UNITY_MCP_STATUS_DIR", str(tmp_path))
    monkeypatch.setattr("transport.legacy.port_discovery.socket.create_connection", lambda *a, **k: (_ for _ in ()).throw(TimeoutError()))
    with socket.socket() as held:
        held.bind(("127.0.0.1", 0))
        held.listen()
        port = held.getsockname()[1]
        status(tmp_path, "aaaa1111", port)
        assert [i.id for i in PortDiscovery.discover_all_unity_instances()] == ["Game@aaaa1111"]
    assert PortDiscovery.discover_all_unity_instances() == []


def test_an_editor_that_takes_a_moment_to_greet_is_waited_for(bridge, tmp_path, monkeypatch):
    """Just after a reload the port is held but nobody answers yet: that is not a closed editor."""
    editor = bridge(lambda count: time.sleep(3))  # too busy for the ping: listed all the same
    status(tmp_path, "aaaa1111", editor.port)
    greeted, connect = [], UnityConnection.connect

    def slow(self, *args, **kwargs):
        greeted.append(1)
        return connect(self, *args, **kwargs) if len(greeted) > 2 else False

    monkeypatch.setattr(UnityConnection, "connect", slow)
    assert uc.UnityConnectionPool().get_connection("Game@aaaa1111").sock is not None
    assert len(greeted) == 3


def test_an_editor_that_never_greets_is_told_apart_from_a_closed_one(bridge, tmp_path, monkeypatch):
    editor = bridge(lambda count: time.sleep(3))  # too busy for the ping: listed all the same
    status(tmp_path, "aaaa1111", editor.port)
    monkeypatch.setattr(UnityConnection, "connect", lambda self, *args, **kwargs: False)
    monkeypatch.setattr(uc.UnityConnectionPool, "CONNECT_WAIT_S", 0.3)
    with pytest.raises(ConnectionError, match="dialog in the editor"):
        uc.UnityConnectionPool().get_connection("Game@aaaa1111")


def test_a_dialog_in_the_editor_is_told_instead_of_waited_for(monkeypatch, bridge, tmp_path):
    """Unity stops at a dialog until somebody clicks: the agent used to wait minutes and learn nothing."""
    monkeypatch.setenv("UNITY_MCP_STATUS_DIR", str(tmp_path))
    editor = bridge(lambda count: time.sleep(20))
    status(tmp_path, "aaaa1111", editor.port, process_id=4242)
    monkeypatch.setattr(uc, "CHECK_EVERY_S", 0.2)
    monkeypatch.setattr(uc, "waiting_dialog", lambda pid: "'Save changes?' (Save, Cancel)" if pid == 4242 else None)
    began = time.monotonic()
    with pytest.raises(EditorDialogOpen, match="Save changes"):
        uc.UnityConnection(port=editor.port, instance_id="Game@aaaa1111").send_command("run_tests", {})
    assert time.monotonic() - began < 5


def test_a_dialog_is_told_over_http_too(monkeypatch):
    monkeypatch.setattr(plugin_hub, "CHECK_EVERY_S", 0.05)
    monkeypatch.setattr(plugin_hub, "waiting_dialog", lambda pid: "'Save changes?'")

    async def ask(process_id):
        future = asyncio.get_running_loop().create_future()
        asyncio.get_running_loop().call_later(0.4, lambda: future.done() or future.set_result("done"))
        return await plugin_hub.PluginHub._answer(future, "run_tests", process_id, 5)

    with pytest.raises(EditorDialogOpen, match="Save changes"):
        asyncio.run(ask(4242))
    assert asyncio.run(ask(None)) == "done"


def test_a_process_without_a_dialog_tells_none():
    assert waiting_dialog(os.getpid()) is None
    assert waiting_dialog(None) is None
