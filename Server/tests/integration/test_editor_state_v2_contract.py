import pytest

from services.registry import get_registered_resources

from .test_helpers import DummyContext


@pytest.mark.asyncio
async def test_editor_state_v2_is_registered_and_has_contract_fields(monkeypatch):
    """
    Canonical editor state resource should be `mcpforunity://editor/state` and conform to v2 contract fields.
    """
    # Import module to ensure it registers its decorator without disturbing global registry state.
    import services.resources.editor_state  # noqa: F401

    resources = get_registered_resources()

    state_res = next(
        (r for r in resources if r.get("uri") == "mcpforunity://editor/state"),
        None,
    )
    assert state_res is not None, (
        "Expected canonical editor state resource `mcpforunity://editor/state` to be registered. "
        "This is required so clients can poll readiness/staleness and avoid tool loops."
    )

    async def fake_send_with_unity_instance(send_fn, unity_instance, command_type, params, **kwargs):
        # Minimal stub payload for v2 resource tests. The server layer should enrich with staleness/advice.
        assert command_type == "get_editor_state"
        return {
            "success": True,
            "data": {
                "schema_version": "unity-mcp/editor_state@2",
                "observed_at_unix_ms": 1730000000000,
                "sequence": 1,
                "compilation": {"is_compiling": False, "is_domain_reload_pending": False},
                "tests": {"is_running": False},
            },
        }

    # Patch transport so the resource can be invoked without Unity running.
    import transport.unity_transport as unity_transport
    monkeypatch.setattr(unity_transport, "send_with_unity_instance", fake_send_with_unity_instance)

    result = await state_res["func"](DummyContext())
    payload = result.model_dump() if hasattr(result, "model_dump") else result
    assert isinstance(payload, dict)

    # Contract assertions (top-level)
    assert payload.get("success") is True
    data = payload.get("data")
    assert isinstance(data, dict)
    assert data.get("schema_version") == "unity-mcp/editor_state@2"
    assert "observed_at_unix_ms" in data
    assert "sequence" in data
    assert "advice" in data
    assert "staleness" in data


def test_scripts_that_do_not_compile_block_the_tools_without_a_wait():
    from services.resources.editor_state import EditorStateData, _enrich_advice_and_staleness, _now_unix_ms

    def advice(**compilation):
        state = _enrich_advice_and_staleness({
            "schema_version": "unity-mcp/editor_state@2", "observed_at_unix_ms": _now_unix_ms(), "sequence": 1,
            "compilation": {"is_compiling": False, **compilation}})
        told = EditorStateData.model_validate(state)
        return told.advice, told.compilation.compilation_failed

    failed, field = advice(compilation_failed=True)
    assert (field, failed.ready_for_tools, failed.blocking_reasons) == (True, False, ["compilation_failed"])
    assert (failed.recommended_next_action, failed.recommended_retry_after_ms) == ("read_console", 0)

    again, _ = advice(compilation_failed=True, is_compiling=True)
    assert (again.blocking_reasons, again.recommended_next_action) == (["compiling"], "retry_later")

    older_package, field = advice()
    assert field is None and older_package.ready_for_tools is True
