---
title: project_audit
sidebar_label: project_audit
description: "Unity's Project Auditor (Unity 6000.6 and later): problems in the code, settings and assets, grouped by rule with file and line, and what is new since the audit before."
---

# `project_audit`

> **Auto-generated** from the Python tool registry. Do not hand-edit outside `<!-- examples:start --><!-- examples:end -->` blocks — the generator (`tools/generate_docs_reference.py`) will overwrite them.

**Group:** `profiling` &nbsp;·&nbsp; **Module:** `services.tools.project_audit`

## Description

Unity's Project Auditor (Unity 6000.6 and later): problems in the code, settings and assets, grouped by rule with file and line, and what is new since the audit before.

- run: audit the project, or some subjects of it. A long audit answers that it still runs: call status, which waits
- status: the result of the last audit, by rule
- issues: every place of a rule (rule, only_new; paged)

## Parameters

| Name | Type | Required | Description |
|------|------|----------|-------------|
| `action` | `Literal['run', 'status', 'issues']` | yes | What to do. |
| `subjects` | `list[Literal['code', 'settings', 'assets', 'scenes']] \| None` | — | What run looks at (default all). |
| `areas` | `list[str] \| None` | — | Keep issues of these areas: CPU, GPU, Memory, BuildSize, BuildTime, LoadTime, IterationTime, Quality, Support, Requirement. |
| `rule` | `str \| None` | — | Rule id for issues, such as PAC2001. |
| `path` | `str \| None` | — | Keep issues whose file contains this. |
| `only_new` | `bool \| None` | — | Only issues the audit before did not have. |
| `include_packages` | `bool \| None` | — | Also issues inside packages (default false). |
| `top` | `int \| None` | — | How many rules to list (default 20). |
| `page_size` | `int \| None` | — | Page size of issues (default 50). |
| `cursor` | `int \| None` | — | Where issues goes on: the answer's next_cursor. |

## Returns

A `dict` containing the Unity response. The exact shape depends on the action.

## Examples

<!-- examples:start -->
*No examples yet. Add usage examples here — they will be preserved across regenerations.*
<!-- examples:end -->

