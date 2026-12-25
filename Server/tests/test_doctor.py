"""doctor: what it says of each state an editor can be in, without any editor."""
from __future__ import annotations

import asyncio
import json
import os
import subprocess
import sys
import time
from types import SimpleNamespace

import httpx
import pytest
from click.testing import CliRunner

import cli.commands.doctor as command
from cli.main import cli
from core.config import config
from models.models import ToolDefinitionModel, ToolParameterModel
from services import doctor
from services.custom_tool_service import CustomToolService
from transport.legacy.port_discovery import PortDiscovery

VERSION = "10.7.1"
PID = 4242
RUNS_UNITY = doctor._runs_unity


@pytest.fixture(autouse=True)
def computer(monkeypatch, tmp_path):
    """A computer with an empty status folder, where the editor's process runs, shows no dialog, and its port is free."""
    state = SimpleNamespace(folder=tmp_path / "status", projects=tmp_path / "projects", running=True, dialog=None, answers=False)
    state.folder.mkdir()
    monkeypatch.setenv("UNITY_MCP_STATUS_DIR", str(state.folder))
    monkeypatch.setattr(config, "http_remote_hosted", False)
    monkeypatch.setattr(doctor, "_runs_unity", lambda pid: state.running)
    monkeypatch.setattr(doctor, "waiting_dialog", lambda pid: state.dialog if pid == PID else None)
    monkeypatch.setattr(PortDiscovery, "_is_held", staticmethod(lambda port: state.answers is not False))
    monkeypatch.setattr(PortDiscovery, "_try_probe_unity_mcp", staticmethod(lambda port: state.answers))
    return state


def project(computer, name="Game", package=VERSION):
    root = computer.projects / name
    (root / "Packages").mkdir(parents=True, exist_ok=True)
    (root / "Packages" / "manifest.json").write_text(json.dumps({"dependencies": {doctor.PACKAGE: package}}))
    return root


def status(computer, root, project_hash="aaaa1111", age=0.0, **more):
    path = computer.folder / f"unity-mcp-status-{project_hash}.json"
    path.write_text(json.dumps({
        "unity_port": 6400, "reloading": False, "reason": "ready", "project_path": f"{root.as_posix()}/Assets",
        "process_id": PID, **more}))
    os.utime(path, (time.time() - age,) * 2)
    return path


def examine(transport="stdio", sessions=(), refused=(), **more):
    return doctor.examine(VERSION, transport, list(sessions), list(refused), **more)


def ids(report):
    return [p["id"] for p in report["problems"]]


def test_all_is_well(computer):
    computer.answers = True
    status(computer, project(computer))
    report = examine()
    assert (report["ok"], report["problems"]) == (True, [])
    assert "Game@aaaa1111" in report["facts"]["editors"][0] and "package 10.7.1" in report["facts"]["editors"][0]
    text = doctor.render(report)
    assert text.startswith("MCP for Unity 10.7.1: all is well\n")
    assert "editors: Game@aaaa1111" in text


def test_no_editor_at_all():
    report = examine()
    assert (report["ok"], ids(report)) == (False, ["no-editor"])


def test_an_editor_closed_long_ago_is_only_counted(computer):
    computer.running = False
    status(computer, project(computer), age=doctor.LEFTOVER_S + 60)
    status(computer, project(computer), "bbbb2222", age=doctor.LEFTOVER_S + 60, process_id=None)  # an older package
    report = examine()
    assert ids(report) == ["no-editor"]
    assert report["facts"]["closed_editors_status_files"] == 2


def test_a_crashed_editor(computer):
    computer.running = False
    status(computer, project(computer), age=120)
    report = examine()
    assert ids(report) == ["editor-gone"] and not report["ok"]
    assert "Game@aaaa1111" in report["problems"][0]["what"] and "2 minutes" in report["problems"][0]["what"]


@pytest.mark.parametrize("more, expected", [
    ({"reason": "port_busy", "reloading": True}, "editor-port-busy"),
    ({"reason": "start_failed"}, "editor-bridge-stopped"),
    ({"reason": "stopped"}, "editor-bridge-stopped"),
    ({"reason": "ready"}, "editor-not-answering"),
    ({"reason": "ready", "process_id": None}, "editor-not-answering"),
    ({"reason": "reloading", "reloading": True, "age": 1000}, "editor-not-answering"),
])
def test_an_open_editor_that_does_not_answer(computer, more, expected):
    status(computer, project(computer), **more)
    report = examine()
    assert ids(report) == [expected] and not report["ok"]


def test_a_reload_is_a_warning(computer):
    status(computer, project(computer), reason="reloading", reloading=True)
    report = examine()
    assert ids(report) == ["editor-reloading"] and report["ok"]


def test_a_dialog_is_named(computer):
    computer.answers, computer.dialog = True, "'Save changes?' (Save, Cancel)"
    status(computer, project(computer), age=60)
    report = examine()
    assert ids(report) == ["editor-dialog"] and "Save changes?" in report["problems"][0]["what"]

    connected = {"project": "Game", "hash": "aaaa1111", "path": str(project(computer)), "process_id": PID}
    assert ids(examine("http", [connected])) == ["editor-dialog"]


def test_an_editor_that_answers_but_does_nothing(computer):
    computer.answers = True
    status(computer, project(computer), age=300)
    report = examine()
    assert ids(report) == ["editor-busy"] and report["ok"]

    computer.answers = None  # it holds its port, too busy to answer in time
    status(computer, project(computer), age=2700, process_id=None)
    silent = examine()
    assert ids(silent) == ["editor-busy"] and "held but silent" in silent["problems"][0]["what"]


def test_the_port_of_a_closed_editor_taken_by_another(computer):
    computer.answers = True
    status(computer, project(computer, "Old"), "bbbb2222", age=300, process_id=None)
    status(computer, project(computer))
    report = examine()
    assert ids(report) == ["editor-not-answering"] and "Old@bbbb2222" in report["problems"][0]["what"]
    assert len(report["facts"]["editors"]) == 1


def test_an_unreadable_status_file(computer):
    path = computer.folder / "unity-mcp-status-cccc3333.json"
    path.write_text("{ half")
    assert ids(examine()) == ["status-file-unreadable", "no-editor"]
    os.utime(path, (time.time() - doctor.LEFTOVER_S - 60,) * 2)
    assert ids(examine()) == ["no-editor"]


def test_an_editor_on_the_other_transport(computer):
    computer.answers = True
    status(computer, project(computer))
    assert ids(examine("http")) == ["editor-on-stdio"]
    assert ids(examine("stdio")) == []


def test_a_package_and_a_server_of_two_releases(computer):
    computer.answers = True
    status(computer, project(computer, package="10.6.0"))
    older = examine()
    assert ids(older) == ["version-mismatch"] and older["ok"]
    assert "manifest.json" in older["problems"][0]["next"]

    status(computer, project(computer, package="11.0.0"))
    assert "configure your client" in examine()["problems"][0]["next"]
    status(computer, project(computer, package="10.7.1-beta.2"))  # the server writes the same one 10.7.1b2
    assert ids(examine()) == []
    status(computer, project(computer, package="https://example.com/fork.git#main"))
    assert ids(examine()) == ["package-version-unknown"]


def test_where_a_project_says_which_package_it_uses(computer):
    root = project(computer, package="https://example.com/mcp.git#main")

    def package(folder, version):
        folder.mkdir(parents=True)
        (folder / "package.json").write_text(json.dumps({"version": version}))

    def lock(version, commit=None):
        (root / "Packages" / "packages-lock.json").write_text(json.dumps(
            {"dependencies": {doctor.PACKAGE: {"version": version, "hash": commit}}}))

    package(root / "Library" / "PackageCache" / f"{doctor.PACKAGE}@0123456789", "10.5.0")
    assert doctor.package_version(root) == "10.5.0"
    package(root / "Library" / "PackageCache" / f"{doctor.PACKAGE}@abcdef0123", "10.7.0")
    lock("https://example.com/mcp.git#main", "abcdef0123456789")
    assert doctor.package_version(root) == "10.7.0"
    lock("https://example.com/mcp.git?path=/MCPForUnity#v10.6.0", "ffff")
    assert doctor.package_version(root) == "10.6.0"
    package(computer.projects / "local", "10.8.0")
    lock("file:../../local")
    assert doctor.package_version(root) == "10.8.0"


def test_a_token_in_the_package_address_is_never_shown(computer):
    computer.answers = True
    for address in ("https://user:s3cret@example.com/mcp.git#main", "https://user:s3cret@example.com/mcp.git#v10.6.0"):
        status(computer, project(computer, package=address))
        report = examine()
        assert report["problems"] and "s3cret" not in json.dumps(report)


def test_a_hosted_server_tells_nothing_of_its_own_computer(computer, monkeypatch):
    monkeypatch.setattr(config, "http_remote_hosted", True)
    computer.running = False
    status(computer, project(computer), age=60)
    report = examine("http", [{"project": "Theirs", "hash": "dddd4444", "path": "/home/them/Theirs"}])
    assert report["problems"] == []
    assert set(report["facts"]) == {"transport", "editors"}


class _Mcp:
    def custom_route(self, _path, methods=None):  # noqa: ARG002
        return lambda fn: fn

    def tool(self, name, description=None):  # noqa: ARG002
        if name == "broken":
            raise ValueError("no such type")
        return lambda fn: fn


def _tool(name, *parameters, built_in=False):
    return ToolDefinitionModel(name=name, is_built_in=built_in, parameters=[ToolParameterModel(name=p) for p in parameters])


def test_refused_custom_tools_are_told_with_their_reason(computer, monkeypatch):
    service = CustomToolService(_Mcp())
    monkeypatch.setattr(service, "_get_builtin_tool_names", lambda: {"read_console", "manage_scene"})
    service.register_global_tools([_tool("shared", "a")], "one")
    service.register_global_tools([
        _tool("read_console"), _tool("manage_scene", built_in=True), _tool("shared", "b"), _tool("broken"),
        _tool("twice", "x", "x"), _tool("fine")], "two")

    refused = service.refused_tools()
    assert [(t["project"], t["tool"]) for t in refused] == [
        ("two", "read_console"), ("two", "shared"), ("two", "broken"), ("two", "twice")]
    assert "fine" in service._global_tools

    computer.answers = True
    status(computer, project(computer))
    report = examine(refused=refused)
    assert ids(report) == ["custom-tool-refused"] * 4 and report["ok"]
    assert "built-in tool has the same name" in doctor.render(report) and "no such type" in doctor.render(report)

    async def no_definition(*args, **kwargs):
        return None

    monkeypatch.setattr(service, "get_tool_definition", no_definition)
    told = asyncio.run(service.execute_tool("two", "read_console", None)).message
    assert "not found for project two" in told and "built-in tool has the same name" in told
    assert "refused" not in asyncio.run(service.execute_tool("one", "read_console", None)).message

    service.register_global_tools([_tool("fine")], "two")  # corrected in the project
    assert service.refused_tools() == []


def _server(monkeypatch, handler):
    real = httpx.Client
    monkeypatch.setattr(command.httpx, "Client", lambda **kw: real(transport=httpx.MockTransport(handler), **kw))


def _no_server(request):
    raise httpx.ConnectError("refused")


def test_the_command_ends_with_the_code_of_its_answer(computer, monkeypatch):
    _server(monkeypatch, _no_server)
    monkeypatch.setattr(command, "get_package_version", lambda: VERSION)
    failed = CliRunner().invoke(cli, ["doctor", "--json"])
    assert failed.exit_code == 1
    assert ids(json.loads(failed.stdout)) == ["no-editor"]

    computer.answers = True
    status(computer, project(computer, package="10.6.0"))
    warned = CliRunner().invoke(cli, ["doctor"])
    assert warned.exit_code == 0
    assert warned.stdout.startswith("MCP for Unity 10.7.1: 1 problem\nwarning  ")
    assert CliRunner().invoke(cli, ["doctor", "--nonsense"]).exit_code == 2


def test_the_command_asks_the_http_server(computer, monkeypatch):
    root = project(computer, package="10.5.0")

    def answer(request):
        if request.url.path == "/health":
            return httpx.Response(200, json={"version": "10.5.0"})
        return httpx.Response(200, json={
            "instances": [{"project": "Game", "hash": "aaaa1111", "path": str(root)}],
            "refused_tools": [{"tool": "mine", "project": "aaaa1111", "reason": "Because.", "next": "Rename it."}]})

    _server(monkeypatch, answer)
    report = json.loads(CliRunner().invoke(cli, ["doctor", "--json"]).stdout)
    assert ids(report) == ["custom-tool-refused"]  # the package is the server's release, whatever this command's is
    assert "http" in report["facts"]["editors"][0]

    _server(monkeypatch, lambda request: httpx.Response(200, text="another program"))
    assert ids(json.loads(CliRunner().invoke(cli, ["doctor", "--json"]).stdout)) == ["http-server-unknown", "no-editor"]


def test_a_process_that_is_no_unity_editor():
    ended = subprocess.Popen([sys.executable, "-c", ""])
    ended.wait()
    assert RUNS_UNITY(os.getpid()) is False
    assert RUNS_UNITY(ended.pid) is False
