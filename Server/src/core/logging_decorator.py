import functools
import inspect
import logging
import re
from typing import Callable, Any

logger = logging.getLogger("mcp-for-unity-server")

# Tool arguments and results can carry credentials (API keys, tokens) and whole files: they are logged at DEBUG
# only, a value under a secret-looking name is masked, and every logged value is bounded.
_SECRET_NAME = re.compile(r"(key|token|secret|password|passwd|authorization|credential|cookie)", re.IGNORECASE)
_MAX_LOGGED = 2000


def _clip(text: str) -> str:
    return text if len(text) <= _MAX_LOGGED else text[:_MAX_LOGGED] + f"... ({len(text)} chars)"


def _bounded(value: Any) -> str:
    return _clip(repr(value))


def _masked(value: Any, name: str = "") -> Any:
    if name and _SECRET_NAME.search(name):
        return "***"
    if isinstance(value, dict):
        return {k: _masked(v, str(k)) for k, v in value.items()}
    if isinstance(value, (list, tuple)):
        masked = [_masked(v) for v in value]
        return tuple(masked) if isinstance(value, tuple) else masked
    return value


def _call(type_label: str, name: str, args: tuple, kwargs: dict) -> str:
    return f"{type_label} '{name}' called with args={_bounded(_masked(args))} kwargs={_bounded(_masked(kwargs))}"


def log_execution(name: str, type_label: str):
    """Decorator to log input arguments and return value of a function (DEBUG, secrets masked, bounded)."""
    def decorator(func: Callable) -> Callable:
        @functools.wraps(func)
        def _sync_wrapper(*args, **kwargs) -> Any:
            if logger.isEnabledFor(logging.DEBUG):
                logger.debug(_call(type_label, name, args, kwargs))
            try:
                result = func(*args, **kwargs)
                if logger.isEnabledFor(logging.DEBUG):
                    logger.debug(f"{type_label} '{name}' returned: {_bounded(_masked(result))}")
                return result
            except Exception as e:
                logger.info(f"{type_label} '{name}' failed: {_clip(str(e))}")
                raise

        @functools.wraps(func)
        async def _async_wrapper(*args, **kwargs) -> Any:
            if logger.isEnabledFor(logging.DEBUG):
                logger.debug(_call(type_label, name, args, kwargs))
            try:
                result = await func(*args, **kwargs)
                if logger.isEnabledFor(logging.DEBUG):
                    logger.debug(f"{type_label} '{name}' returned: {_bounded(_masked(result))}")
                return result
            except Exception as e:
                logger.info(f"{type_label} '{name}' failed: {_clip(str(e))}")
                raise

        return _async_wrapper if inspect.iscoroutinefunction(func) else _sync_wrapper
    return decorator
