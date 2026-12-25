import json
import sys

import click
import httpx

from cli.utils.connection import get_config
from core.telemetry import get_package_version
from services import doctor as report


@click.command("doctor")
@click.option("--json", "as_json", is_flag=True, help="Print the report as JSON.")
def doctor(as_json: bool):
    """Say whether the server and the Unity editors are fine, and if not, why and what to do next.

    Reads only, and needs neither an editor nor a server. Exit code: 0 fine (warnings included), 1 an error, 2 wrong use.
    """
    config = get_config()
    address = f"http://{config.host}:{config.port}"
    version = get_package_version()
    sessions, refused, found, server_version = [], [], [], None
    try:
        # Windows takes two seconds to refuse a free port.
        with httpx.Client(base_url=address, timeout=5) as client:
            server_version = client.get("/health").raise_for_status().json()["version"]
            answer = client.get("/api/instances").raise_for_status().json()
            sessions, refused = answer["instances"], answer.get("refused_tools", [])
        server = f"{server_version} at {address}"
    except httpx.ConnectError:
        server = f"none at {address}; it is needed by editors and clients set to HTTP, and by the other unity-mcp commands"
    except (httpx.HTTPError, ValueError, KeyError, TypeError) as exc:
        server = f"unknown at {address}"
        found.append(report.problem(
            "http-server-unknown", "warning", f"What answers at {address} did not say which editors are connected to it.",
            f"{type(exc).__name__}: it may be another program, a hosted server or a server that is stuck.",
            "Give the server's address with --host and --port, or start it again."))

    result = report.examine(
        version, "command line", sessions, refused, found=found, facts={"http_server": server},
        server="the server" if server_version else "this command", server_version=server_version)
    click.echo(json.dumps(result, indent=2) if as_json or config.format == "json" else report.render(result))
    sys.exit(0 if result["ok"] else 1)
