"""uvx checks the whole repository out in the user's cache, where Windows allows 260 characters in all."""
import subprocess
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
LONGEST = 140


def test_every_path_leaves_room_for_the_cache_folder_on_windows():
    tracked = subprocess.run(
        ["git", "ls-files", "-z"], cwd=REPO_ROOT, capture_output=True, check=True
    ).stdout.decode("utf-8").split("\0")
    assert len(tracked) > 1, "git listed no file"
    assert [path for path in tracked if len(path) > LONGEST] == []
