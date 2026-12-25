---
title: doctor
sidebar_label: doctor
description: "Says whether the server and the Unity editors are fine, and if not, why and what to do next."
---

# `doctor`

> **Auto-generated** from the Python tool registry. Do not hand-edit outside `<!-- examples:start --><!-- examples:end -->` blocks — the generator (`tools/generate_docs_reference.py`) will overwrite them.

**Group:** `core` &nbsp;·&nbsp; **Module:** `services.tools.doctor`

## Description

Says whether the server and the Unity editors are fine, and if not, why and what to do next. Call it when a command fails or no editor answers: it needs no editor. Finds an editor that closed, crashed, reloads, waits on a dialog or lost its port, a package and a server of two releases, and custom tools that were refused. Reads only.

## Parameters

_No parameters._

## Returns

A `dict` containing the Unity response. The exact shape depends on the action.

## Examples

<!-- examples:start -->
*No examples yet. Add usage examples here — they will be preserved across regenerations.*
<!-- examples:end -->

