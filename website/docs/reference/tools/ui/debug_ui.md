---
title: debug_ui
sidebar_label: debug_ui
description: "UI Toolkit's debugger on the live game (or an editor window): why an element looks as it does, why it does not receive a press, how the layout is made."
---

# `debug_ui`

> **Auto-generated** from the Python tool registry. Do not hand-edit outside `<!-- examples:start --><!-- examples:end -->` blocks — the generator (`tools/generate_docs_reference.py`) will overwrite them.

**Group:** `ui` &nbsp;·&nbsp; **Module:** `services.tools.debug_ui`

## Description

UI Toolkit's debugger on the live game (or an editor window): why an element looks as it does, why it does not receive a press, how the layout is made. Changes no file.

- why_no_press: what stops a press from reaching an element: something in front, disabled, ignored, no size, off screen
- inspect: its layout, resolved styles, and the rules that set them with file and line, the winner first (property, all)
- tree: the live elements, one per line (selector, depth; paged)
- layout: what overlaps, is written over another text, goes past its parent or has no size; view draws the boxes over the game (wireframe, levels, kinds, spacing, overlaps)
- isolate: only the selected parts stay visible, where they stand
- try_style: set styles on the live element to see the effect (styles); revert_styles puts everything back, views and isolated parts too
- panels: the game's live panels

## Parameters

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `action` | `Literal['panels', 'tree', 'inspect', 'why_no_press', 'layout', 'isolate', 'try_style', 'revert_styles']` | yes | What to do. |
| `selector` | `str \| None` | — | Which element: #name, .class or Type, one inside another, such as '.shop Button#buy'. |
| `index` | `int \| None` | — | Which one when several match (default 0). |
| `panel` | `str \| None` | — | Part of the panel's name (default all of the game's). |
| `window` | `str \| None` | — | Title of an open editor window to look in instead of the game. |
| `property` | `str \| None` | — | Only styles whose name starts with this, such as margin. |
| `all` | `bool \| None` | — | Every resolved style instead of the main ones. |
| `view` | `Literal['wireframe', 'levels', 'kinds', 'spacing', 'overlaps'] \| None` | — | What layout draws over the game (default nothing, only the list). |
| `styles` | `dict[str, str] \| None` | — | USS properties to try, such as {"width": "50%"}. |
| `x` | `float \| None` | — | Where to press, in the panel's coordinates (default the element's middle). |
| `y` | `float \| None` | — | Where to press, in the panel's coordinates. |
| `depth` | `int \| None` | — | How many levels tree goes down (default 8). |
| `page_size` | `int \| None` | — | Lines of tree per page (default 80). |
| `cursor` | `int \| None` | — | Where tree goes on: the answer's next_cursor. |

## Returns

A `dict` containing the Unity response. The exact shape depends on the action.

## Examples

<!-- examples:start -->
*No examples yet. Add usage examples here — they will be preserved across regenerations.*
<!-- examples:end -->

