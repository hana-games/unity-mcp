"""The doctor tool in the real server, spoken to over stdio."""
from __future__ import annotations

import pytest

from .test_agents_sharing_stdio import Editor, connection, editors, listed  # noqa: F401


@pytest.mark.asyncio
async def test_it_answers_when_the_project_of_the_client_is_closed(tmp_path) -> None:
    async with connection(tmp_path, UNITY_MCP_PROJECT="closed-game") as client:
        report = (await client.call_tool("doctor", {})).structured_content
        assert report["ok"] is False
        assert [p["id"] for p in report["problems"]] == ["project-not-open", "no-editor"]
        assert not [fact for fact in report["facts"] if fact.startswith("group_")]  # stdio shows every group


@pytest.mark.asyncio
async def test_it_sees_the_open_editors_and_the_groups_that_are_off(editors, tmp_path) -> None:  # noqa: F811
    async with connection(tmp_path) as client:
        await listed(client, "package_tool")
        await client.call_tool("manage_tools", {"action": "deactivate", "group": "profiling"})
        for path in tmp_path.glob("unity-mcp-status-*.json"):
            path.touch()  # an open editor writes it all the time; the server may take long to start
        report = (await client.call_tool("doctor", {})).structured_content
        assert len(report["facts"]["editors"]) == 2
        assert "group='profiling'" in report["facts"]["group_profiling"] and "group_ui" not in report["facts"]
        # Their projects are not on this disk.
        assert [p["id"] for p in report["problems"]] == ["package-version-unknown"] * 2
