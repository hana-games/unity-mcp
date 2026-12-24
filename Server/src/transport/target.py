"""Which Unity project a call is for, and which one answered it.

A project's folder name says little when several projects share it, so the path travels with the id. The answer
names the editor the command was really sent to, recorded where it is sent, never the one a caller hoped for.
"""
from __future__ import annotations

import json
from contextvars import ContextVar
from functools import lru_cache
from itertools import islice
from pathlib import Path, PureWindowsPath
from typing import Any, Iterable
from urllib.parse import parse_qsl, urlencode

from core.config import config

PROJECT_HEADER = "X-Unity-Project"
PROJECT_VARIABLE = "UNITY_MCP_PROJECT"
PROJECT_FIELD = "unity_project"
CALL_PARAMETER = "unity_instance"

# The call's own list: tools may answer from another task, which copies the variable but shares the list.
_reached: ContextVar[list[str] | None] = ContextVar("unity_projects_reached", default=None)


def describe(name: str | None, project_hash: str | None, path: str | None = None) -> str:
    label = f"{name or 'Unknown'}@{project_hash}" if project_hash else (name or "Unknown")
    product = product_name(path)
    if product and product != name:
        label = f"{label} [{product}]"
    return f"{label} ({path})" if path else label


def product_name(path: str | None) -> str | None:
    """The name the game shows, read from the project's settings: many projects keep Unity in a folder of the same name."""
    if not path or config.http_remote_hosted:  # a hosted server does not open a path its client sent
        return None
    folder = Path(path)
    settings = (folder.parent if folder.name.lower() == "assets" else folder) / "ProjectSettings" / "ProjectSettings.asset"
    try:
        return _read_product(settings, settings.stat().st_mtime_ns)
    except (OSError, ValueError):
        return None


@lru_cache(maxsize=64)
def _read_product(settings: Path, _changed: int) -> str | None:
    with settings.open(encoding="utf-8", errors="replace") as text:
        for line in islice(text, 60):
            key, _, value = line.strip().partition(": ")
            if key == "productName":
                if value.startswith('"'):
                    return json.loads(value)
                return value[1:-1].replace("''", "'") if value.startswith("'") else value or None
    return None


def collect() -> list[str]:
    reached: list[str] = []
    _reached.set(reached)
    return reached


def reached(project: str) -> None:
    projects = _reached.get()
    if projects is not None and project not in projects:
        projects.append(project)


def matches(wanted: str, name: str | None, project_hash: str | None, path: str | None) -> bool:
    """Name@hash, a hash prefix of six characters or more, the product name, the project's path or the end of it (my-game/client),
    or a full path around or inside the project, such as the folder the caller works in."""
    wanted = wanted.strip()
    if not wanted:
        return False
    full = (project_hash or "").lower()
    if "@" in wanted:
        return bool(full) and wanted.lower() == f"{name}@{full}".lower()
    if len(wanted) >= 6 and full.startswith(wanted.lower()):
        return True
    if wanted.lower() == (product_name(path) or "").lower():
        return True
    asked, own = _parts(wanted), _parts(path or "")
    if not asked or not own:
        return False
    if _is_full(wanted) and _is_full(path or ""):
        shared = min(len(asked), len(own))
        return asked[:shared] == own[:shared]
    return own[-len(asked):] == asked


def _is_full(path: str) -> bool:
    return PureWindowsPath(path).is_absolute() or path.startswith(("/", "\\"))


def matching(wanted: str, editors: Iterable[Any]) -> list[Any]:
    return [e for e in editors if matches(wanted, *(getattr(e, field, None) for field in ("name", "hash", "path")))]


def pick(wanted: str, editors: Iterable[Any]) -> Any | None:
    """The one editor a product name or a folder names, None when none does. Raises ValueError when several do."""
    found = matching(wanted, editors)
    if len(found) > 1:
        named = "; ".join(describe(e.name, e.hash, getattr(e, "path", None)) for e in found)
        raise ValueError(f"'{wanted}' names several open projects: {named}. Pass the Name@hash of one.")
    return found[0] if found else None


def declare(tool: Any) -> Any:
    """The tool as a client sees it, with the project of one call among its parameters: clients drop what a schema does not name."""
    schema = getattr(tool, "parameters", None)
    if schema is None:
        return tool
    properties = schema.get("properties") or {}
    if CALL_PARAMETER in properties:
        return tool
    return tool.model_copy(update={"parameters": {**schema, "type": "object", "properties": {**properties, CALL_PARAMETER: {
        "type": "string", "description": "Project this call is for (Name@hash). Pass it when several are open."}}}})


def from_uri(uri: str) -> tuple[str, str | None]:
    """A resource address without its unity_instance, and that project."""
    address, _, query = uri.partition("?")
    fields = parse_qsl(query, keep_blank_values=True)
    wanted = next((value for name, value in fields if name == CALL_PARAMETER), None)
    if wanted is None:
        return uri, None
    rest = urlencode([field for field in fields if field[0] != CALL_PARAMETER])
    return f"{address}?{rest}" if rest else address, wanted


def _parts(path: str) -> list[str]:
    """The project's folder: over stdio an editor names its Assets folder instead."""
    parts = [part for part in path.replace("\\", "/").lower().split("/") if part and part != "."]
    return parts[:-1] if parts[-1:] == ["assets"] else parts


def name_project(result: Any, projects: list[str]) -> Any:
    """Add the project to an answer that is a JSON object; anything else is left as it is."""
    if not projects:
        return result
    project = projects[0] if len(projects) == 1 else projects
    structured = getattr(result, "structured_content", None)
    if isinstance(structured, dict) and PROJECT_FIELD not in structured:
        structured[PROJECT_FIELD] = project
    for block in getattr(result, "content", None) or []:
        text = getattr(block, "text", None)
        if isinstance(text, str) and text.startswith('{"') and f'"{PROJECT_FIELD}"' not in text[:400]:
            block.text = f"{{{json.dumps(PROJECT_FIELD)}:{json.dumps(project, ensure_ascii=False)},{text[1:]}"
            break
    return result
