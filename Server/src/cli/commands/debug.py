import json

import click
from cli.utils.connection import handle_unity_errors, run_command, get_config
from cli.utils.output import format_output


@click.group("debug")
def debug():
    """Find a problem of the running game: frames, memory, draw calls, UI, a debug build, the project."""


def _command(name: str, tool: str, actions: list[str], help_text: str):
    """One command per tool: the action, then any of the tool's parameters as key=value."""
    @debug.command(name, help=help_text)
    @click.argument("action", type=click.Choice(actions))
    @click.argument("params", nargs=-1, metavar="[KEY=VALUE]...")
    @handle_unity_errors
    def command(action, params):
        values = {"action": action}
        for param in params:
            key, separator, value = param.partition("=")
            if not separator:
                raise click.BadParameter(f"'{param}' is not key=value")
            try:
                values[key] = json.loads(value)
            except ValueError:
                values[key] = value
        config = get_config()
        click.echo(format_output(run_command(tool, values, config), config.format))


_command("frames", "manage_profiler",
         ["analyze_frames", "get_frame", "capture_save", "capture_load", "capture_list", "capture_compare", "open_standalone_profiler"],
         "Why a frame is slow, its call tree, captures saved, loaded and compared.")
_command("memory", "manage_profiler",
         ["memory_analyze", "memory_objects", "memory_holders", "memory_compare_snapshots"],
         "What fills the memory, and what keeps an object alive.")
_command("draws", "manage_profiler",
         ["frame_debugger_analyze", "frame_debugger_get_events", "frame_debugger_get_event"],
         "What is drawn, and why batches break.")
_command("player", "debug_player",
         ["list", "connect", "disconnect", "status", "log", "start", "stop"],
         "The game outside the editor: a development build.")
_command("ui", "debug_ui",
         ["panels", "tree", "inspect", "why_no_press", "layout", "isolate", "try_style", "revert_styles"],
         "Why an element looks as it does, or receives no press, and how the layout is made.")
_command("audit", "project_audit", ["run", "status", "issues"], "Unity's Project Auditor.")
