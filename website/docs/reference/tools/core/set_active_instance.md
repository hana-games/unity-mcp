---
title: set_active_instance
sidebar_label: set_active_instance
description: "Choose the Unity editor this client session works on."
---

# `set_active_instance`

> **Auto-generated** from the Python tool registry. Do not hand-edit outside `<!-- examples:start --><!-- examples:end -->` blocks — the generator (`tools/generate_docs_reference.py`) will overwrite them.

**Group:** `core` &nbsp;·&nbsp; **Module:** `services.tools.set_active_instance`

## Description

Choose the Unity editor this client session works on. Accepts Name@hash, hash prefix, or port number (stdio only). Agents sharing one connection share this choice: once made, another project is refused unless switch=true; an agent beside others passes unity_instance on each call instead.

## Parameters

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `instance` | `str` | yes | Target instance (Name@hash, hash prefix, or port number in stdio mode) |
| `switch` | `bool` | — | Move a session that already chose another project to this one |

## Returns

A `dict` containing the Unity response. The exact shape depends on the action.

## Examples

<!-- examples:start -->
*No examples yet. Add usage examples here — they will be preserved across regenerations.*
<!-- examples:end -->

