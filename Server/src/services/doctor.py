"""Whether the server and the editors it can see are fine, and if not, why and what to do next. It reads only.

One report for the `doctor` tool and the `unity-mcp doctor` command; neither needs an editor.
"""
from __future__ import annotations

import json
import re
import subprocess
import sys
import time
from pathlib import Path
from typing import Any, NamedTuple

from core.config import config
from transport import target
from transport.editor_dialog import waiting_dialog
from transport.legacy.port_discovery import PortDiscovery
from utils.log_paths import resolve_log_dir

NAME = "MCP for Unity"
PACKAGE = "com.coplaydev.unity-mcp"
LEFTOVER_S = 3600  # a status file this old whose editor is gone is a leftover, not news
QUIET_S = 30  # an editor writes its status twice a second
WINDOW = "Window > MCP for Unity"


class Editor(NamedTuple):
    """What a status file says of the editor that writes it."""
    state: str  # open, unusable, unreadable or leftover
    name: str = ""
    project: str | None = None
    port: int | None = None
    trouble: dict[str, str] | None = None


def problem(id: str, level: str, what: str, why: str, next: str) -> dict[str, str]:
    return {"id": id, "level": level, "what": what, "why": why, "next": next}


def examine(
    version: str,
    transport: str,
    sessions: list[dict[str, Any]],
    refused: list[dict[str, str]],
    *,
    server: str = "this server",
    server_version: str | None = None,
    found: list[dict[str, str]] = (),
    facts: dict[str, Any] | None = None,
) -> dict[str, Any]:
    """The report. `sessions` are the editors connected over HTTP (project, hash, path, process_id); `found` holds
    what the caller already knows is wrong; `server` and `server_version` say what the packages are compared with."""
    # A hosted server's own disk and processes are not its clients' business, and it never opens a path they sent.
    hosted = bool(config.http_remote_hosted)
    release = server_version or version
    problems, editors = list(found), []
    facts = {"transport": transport, **(facts or {})}
    explained = False  # an editor that cannot be used has its own problem

    for session in sessions:
        name = _describe(session.get("project"), session.get("hash"), session.get("path"))
        line = f"{name}, http"
        if not hosted:
            if dialog := waiting_dialog(session.get("process_id")):
                problems.append(_dialog(name, dialog))
            line += _check_package(name, session.get("path"), server, release, problems)
        editors.append(line)

    if not hosted:
        facts["log_file"] = str(Path(resolve_log_dir()) / "unity_mcp_server.log")
        facts["status_folder"] = str(PortDiscovery.get_registry_dir())
        connected = {session.get("hash") for session in sessions}
        stdio, leftovers = [], 0
        for path in sorted(PortDiscovery.get_registry_dir().glob("unity-mcp-status-*.json")):
            if path.stem.rpartition("-")[2] in connected:
                continue
            editor = _read_editor(path)
            leftovers += editor.state == "leftover"
            explained |= editor.state == "unusable"
            if editor.trouble:
                problems.append(editor.trouble)
            if editor.state == "open":
                package = _check_package(editor.name, editor.project, server, release, problems)
                stdio.append(f"{editor.name}, stdio port {editor.port}{package}")
        if leftovers:
            facts["closed_editors_status_files"] = leftovers
        if transport == "http" and stdio and not sessions:
            explained = True
            problems.append(problem(
                "editor-on-stdio", "error", f"No editor is connected to this HTTP server, but one is open on stdio: {'; '.join(stdio)}.",
                "The transport chosen in that editor is stdio, and this server only reaches editors connected over HTTP.",
                f"In that editor, open {WINDOW}, choose HTTP and press Connect; or start this server with --transport stdio."))
        editors += stdio

    if not editors and not explained:
        problems.append(problem(
            "no-editor", "error", "No Unity editor is reachable.",
            "None is connected over HTTP" + ("." if hosted else ", and no open one wrote a status file (stdio). "
                                             "An editor set to HTTP shows only in the server it connects to."),
            f"Open the project in Unity, then {WINDOW}: choose the transport your client uses and start the session."))
    if editors:
        facts["editors"] = editors

    for tool in refused:
        problems.append(problem(
            "custom-tool-refused", "warning", f"The custom tool '{tool['tool']}' of {tool['project'] or 'the open project'} was not registered.",
            tool["reason"], tool["next"]))

    return {"name": NAME, "version": version, "ok": all(p["level"] != "error" for p in problems), "problems": problems, "facts": facts}


def render(report: dict[str, Any]) -> str:
    count = len(report["problems"])
    lines = [f"{report['name']} {report['version']}: " + (f"{count} problem{'s' if count > 1 else ''}" if count else "all is well")]
    for item in report["problems"]:
        lines.append(f"{item['level']}  {item['what']}")
        if item["why"]:
            lines.append(f"  why: {item['why']}")
        lines.append(f"  next: {item['next']}")
    for key, value in report["facts"].items():
        lines += [f"{key}: {one}" for one in (value if isinstance(value, list) else [value])]
    return "\n".join(lines)


def _root(project: str | None) -> Path | None:
    """The project's folder: a status file names its Assets folder."""
    if not project:
        return None
    folder = Path(project)
    return folder.parent if folder.name.lower() == "assets" else folder


def _describe(name: str | None, project_hash: str | None, project: str | None) -> str:
    root = _root(project)
    return target.describe(name or (root.name if root else None), project_hash, root.as_posix() if root else None)


def _ago(seconds: float) -> str:
    for size, unit in ((86400, "day"), (3600, "hour"), (60, "minute")):
        if seconds >= size:
            count = int(seconds // size)
            return f"{count} {unit}{'s' if count > 1 else ''}"
    return f"{int(seconds)} s"


def _dialog(name: str, dialog: str) -> dict[str, str]:
    return problem("editor-dialog", "error", f"The editor of {name} shows the dialog {dialog}.",
                   "Unity does nothing more until somebody answers it.",
                   "Answer it in the editor's window; the command that waits then goes on, do not send it again.")


def _read_editor(path: Path) -> Editor:
    try:
        age = max(0.0, time.time() - path.stat().st_mtime)
    except OSError:
        return Editor("leftover")  # closed in this instant
    try:
        status = PortDiscovery.read_status(path)
        if not isinstance(status, dict):
            raise ValueError("it holds no object")
    except (OSError, ValueError) as exc:
        if age >= LEFTOVER_S:
            return Editor("leftover")
        return Editor("unreadable", trouble=problem(
            "status-file-unreadable", "warning", f"The status file {path} cannot be read.", f"{type(exc).__name__}: {exc}",
            "Restart the editor that writes it; when none is open, delete the file."))

    project_hash = path.stem.rpartition("-")[2]
    project, port, reason = status.get("project_path"), status.get("unity_port"), status.get("reason") or "unknown"
    name = _describe(None, project_hash, project)
    process_id = status.get("process_id")
    running = _runs_unity(process_id) if isinstance(process_id, int) else None

    def unusable(*told: str) -> Editor:
        return Editor("unusable", trouble=problem(*told))

    if running is False:
        if age >= LEFTOVER_S:
            return Editor("leftover")
        return unusable(
            "editor-gone", "error", f"The editor of {name} is no longer running; it was last seen {_ago(age)} ago.",
            f"Its process {process_id} ended and left its status file, which a normal close removes: it crashed, was killed, "
            "or closed while its bridge was stopped or reloading. Which one is not known.",
            "Open the project again in Unity. The end of Unity's Editor.log (Editor-prev.log once it is open again) tells of a crash.")
    if running and (dialog := waiting_dialog(process_id)):
        return Editor("unusable", trouble=_dialog(name, dialog))

    # The port of a closed editor is taken by the next one, so an answer counts only for the last that claimed it.
    answers: bool | None = False
    if isinstance(port, int) and PortDiscovery._is_held(port) and PortDiscovery.project_on(port) == project_hash:
        answers = PortDiscovery._try_probe_unity_mcp(port)
    if answers or (answers is None and (running or age < LEFTOVER_S)):
        if age < QUIET_S:
            return Editor("open", name, project, port)
        looked = "No dialog was found. " if running and sys.platform == "win32" else "A dialog may wait for an answer; that cannot be seen from here. "
        return Editor("open", name, project, port, problem(
            "editor-busy", "warning",
            f"The editor of {name} is there but has done nothing for {_ago(age)}." if answers else
            f"The port {port} of the editor of {name} is held but silent, and the editor has written nothing for {_ago(age)}.",
            looked + "It may import, compile, run a long command or be slowed in the background: which one is not known.",
            "Look at its window. When nothing waits for an answer there, let it finish and call doctor again."))

    if status.get("reloading") and reason != "port_busy" and age < PortDiscovery.RELOAD_GRACE:
        return unusable(
            "editor-reloading", "warning", f"The editor of {name} is reloading its scripts, since {_ago(age)}.",
            "Its connection closes during a reload and comes back by itself.", "Wait a few seconds and send the command again.")
    if running is None and age >= LEFTOVER_S:
        return Editor("leftover")

    restart = f"In that editor, open {WINDOW} and start the session again; its Console says what went wrong."
    if reason == "port_busy":
        return unusable(
            "editor-port-busy", "error", f"The editor of {name} could not take the port {port}.", "Another program holds it.",
            f"The editor chooses another port after a few seconds. If it does not, close what holds {port}. {restart}")
    if reason in ("start_failed", "stopped"):
        return unusable(
            "editor-bridge-stopped", "error", f"The editor of {name} is not listening on the port {port}.",
            "Its bridge failed to start." if reason == "start_failed" else "Its bridge did not start again after a script reload.", restart)
    if running:
        why = f"Its process {process_id} runs, but its bridge does not answer; the last state it wrote is '{reason}', {_ago(age)} ago. The cause is not known."
    else:
        why = (f"The last state it wrote is '{reason}', {_ago(age)} ago. Its process is not known, so whether it closed, crashed or froze is not either.")
    return unusable(
        "editor-not-answering", "error", f"The editor of {name} does not answer on the port {port}.", why,
        f"Look whether Unity is open on this project. If it is not, open it. {restart}")


def _runs_unity(process_id: int) -> bool | None:
    """Whether this process is a Unity editor that runs: a number is given again once its process ended. None when the system does not tell."""
    if sys.platform != "win32":
        try:
            command = subprocess.run(["ps", "-p", str(process_id), "-o", "comm="], capture_output=True, text=True, timeout=5).stdout
        except (OSError, subprocess.SubprocessError):
            return None
        return "unity" in Path(command.strip()).name.lower()
    import ctypes
    from ctypes import wintypes

    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel32.OpenProcess.restype = wintypes.HANDLE
    kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel32.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
    kernel32.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
    process = kernel32.OpenProcess(0x1000, False, process_id)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not process:
        return False if ctypes.get_last_error() == 87 else None  # ERROR_INVALID_PARAMETER: no such process
    try:
        code, size, image = wintypes.DWORD(), wintypes.DWORD(1024), ctypes.create_unicode_buffer(1024)
        if kernel32.GetExitCodeProcess(process, ctypes.byref(code)) and code.value != 259:  # STILL_ACTIVE
            return False
        if not kernel32.QueryFullProcessImageNameW(process, 0, image, ctypes.byref(size)):
            return None
        return "unity" in Path(image.value).name.lower()
    finally:
        kernel32.CloseHandle(process)


def _check_package(name: str, project: str | None, server: str, release: str, problems: list[dict[str, str]]) -> str:
    """Adds the problem of a package and a server of two releases; returns the package's version for the editor's line."""
    root = _root(project)
    package = package_version(root) if root else None
    ours, theirs = _release(release), _release(package)
    if not ours or not theirs:
        problems.append(problem(
            "package-version-unknown", "warning", f"The package of {name} could not be compared with {server}.",
            f"The version of {server} is '{release}'; the package's is " + (f"'{package}'." if package else "not found in the project's Packages and Library folders."),
            f"Read the package's version in {WINDOW}: it should be the server's."))
    elif ours != theirs:
        problems.append(problem(
            "version-mismatch", "warning", f"The package of {name} is {package}, {server} is {release}.",
            "A package starts the server of its own release: with another one, tools and parameters may be missing or refused.",
            f"Move the package to {release} in the project's Packages/manifest.json." if theirs < ours else
            f"In that editor, open {WINDOW} and configure your client again: it then starts the server {package}. Restart the client after."))
    return f", package {package or 'of an unknown version'}"


def _release(version: str | None) -> tuple[int, ...] | None:
    """The numbers alone: the same prerelease is written 1.2.3-beta.4 by the package and 1.2.3b4 by the server."""
    numbers = re.match(r"v?(\d+)\.(\d+)\.(\d+)", version or "")
    return tuple(int(number) for number in numbers.groups()) if numbers else None


def _json(path: Path) -> dict[str, Any]:
    try:
        content = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return {}
    return content if isinstance(content, dict) else {}


def package_version(root: Path) -> str | None:
    """The version of our package that a project uses, read from its files."""
    packages, cache = root / "Packages", root / "Library" / "PackageCache"
    entry: Any = (_json(packages / "packages-lock.json").get("dependencies") or {}).get(PACKAGE) \
        or (_json(packages / "manifest.json").get("dependencies") or {}).get(PACKAGE)
    entry = entry if isinstance(entry, dict) else {"version": entry}
    # Never shown: a git address may carry a token.
    source, commit = str(entry.get("version") or ""), str(entry.get("hash") or "")

    cached = list(cache.glob(f"{PACKAGE}@*"))
    folders = [packages / source[5:]] if source.startswith("file:") else []
    folders += [folder for folder in cached if commit and commit.startswith(folder.name.rpartition("@")[2])]
    for folder in folders:
        if version := _json(folder / "package.json").get("version"):
            return str(version)
    if tag := re.search(r"(?:^|#)v?(\d+\.\d+\.\d+[^#]*)$", source):
        return tag[1]
    for folder in [packages / PACKAGE, root / "Assets" / "MCPForUnity", *(cached if len(cached) == 1 else [])]:
        if version := _json(folder / "package.json").get("version"):
            return str(version)
    return None
