---
title: set_active_instance
sidebar_label: set_active_instance
description: "Choose the Unity editor this whole connection works on."
---

# `set_active_instance`

> **Auto-generated** from the Python tool registry. Do not hand-edit outside `<!-- examples:start --><!-- examples:end -->` blocks — the generator (`tools/generate_docs_reference.py`) will overwrite them.

**Group:** `core` &nbsp;·&nbsp; **Module:** `services.tools.set_active_instance`

## Description

Choose the Unity editor this whole connection works on. Accepts Name@hash, a hash prefix, the product name, your own folder when the project is in it, or a port number (stdio only). Every agent sharing the connection gets this choice: with several projects open, pass unity_instance on each call instead.

## Parameters

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `instance` | `str` | yes | Target project: Name@hash, hash prefix, product name, a folder around or inside it, or port number (stdio) |
| `switch` | `bool` | — | Move the connection from the project it already chose, for every agent on it |

## Returns

A `dict` containing the Unity response. The exact shape depends on the action.

## Examples

<!-- examples:start -->
*No examples yet. Add usage examples here — they will be preserved across regenerations.*
<!-- examples:end -->

