"""The dialog an open editor waits on: it does nothing more until somebody answers, and only its window says so."""
from __future__ import annotations

import sys

CHECK_EVERY_S = 2.0


class EditorDialogOpen(Exception):
    """Unity holds the command, but a dialog stops the editor."""

    def __init__(self, command_type: str, dialog: str):
        super().__init__(
            f"The Unity editor shows the dialog {dialog} and does nothing until somebody answers it. "
            f"'{command_type}' goes on after that: look at the editor's state instead of sending it again.")


def waiting_dialog(process_id: int | None) -> str | None:
    """Title, buttons and text of the dialog this process shows; None when there is none, or when this system does not tell."""
    if not process_id or sys.platform != "win32":
        return None
    import ctypes
    from ctypes import wintypes

    user32 = ctypes.WinDLL("user32")
    callback = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    user32.EnumWindows.argtypes = [callback, wintypes.LPARAM]
    user32.EnumChildWindows.argtypes = [wintypes.HWND, callback, wintypes.LPARAM]
    user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
    user32.IsWindowVisible.argtypes = [wintypes.HWND]
    user32.GetWindowTextW.argtypes = user32.GetClassNameW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]

    def read(function, window) -> str:
        text = ctypes.create_unicode_buffer(400)
        function(window, text, len(text))
        return text.value

    dialogs: list[int] = []

    def top(window, _):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(window, ctypes.byref(owner))
        if owner.value == process_id and user32.IsWindowVisible(window) and read(user32.GetClassNameW, window) == "#32770":
            dialogs.append(window)
        return True

    user32.EnumWindows(callback(top), 0)
    for dialog in dialogs:
        parts: list[tuple[str, str]] = []

        def child(window, _):
            parts.append((read(user32.GetClassNameW, window), read(user32.GetWindowTextW, window)))
            return True

        user32.EnumChildWindows(dialog, callback(child), 0)
        # A progress bar is a dialog too, and closes by itself.
        if any(kind == "msctls_progress32" for kind, _ in parts):
            continue
        buttons = [text.replace("&", "") for kind, text in parts if kind == "Button" and text]
        told = " ".join(" ".join(text for kind, text in parts if kind == "Static" and text).split())
        return f"'{read(user32.GetWindowTextW, dialog)}'" + (f" ({', '.join(buttons)})" if buttons else "") + (f", saying: {told}" if told else "")
    return None
