# Working agreement (this fork)

- **This repository is public.** Never reference internal or other projects in docs, TODO.md, code comments,
  commit messages or issues: no game titles, no private repository names, no credentials, no customer data.
  Speak generically ("downstream projects", "games built on this server").
- **Default branch is `main`** — we ship stable releases from it: pull requests target `main`, release
  tags are cut from `main`. `beta` is kept only as the upstream-tracking branch: follow improvements from
  `beta` and merge them into `main`; never release from `beta` here.
- **CI/CD is self-hosted only.** Every `runs-on` must be the self-hosted label set (`self-hosted`, `Linux`,
  `ARM64`, plus `Unity` for jobs that launch the editor) — never `ubuntu-latest` or any other GitHub-hosted
  runner. Edit the workflows *before* pushing: a push must never trigger a hosted runner. A job that a pull
  request can trigger skips fork pull requests (the repository is public; the runners are ours). Two workflows
  remain: `python-tests.yml` and `release.yml` (on a push to `main` that moves the version, or by hand: it releases
  the version committed in `MCPForUnity/package.json` as tag `v<version>`, once - a version already tagged ends
  the run without doing anything, so bumping the version is how a release is cut). The Unity-editor workflows (compile check, unity tests, e2e
  bridge) need x64 Unity images, so those suites run locally; upstream's docs, stats and beta workflows are
  removed here and disabled in the repository settings, so `beta`'s copies never run either.
- **Keep receiving upstream.** This fork evolves alongside CoplayDev/unity-mcp, it does not replace it: our
  changes are additions (custom-tool images, the fork's own server source, the self-hosted CI) on top of
  upstream's work, never a divergence. Sync regularly and before every release:
  `git fetch upstream`, fast-forward `beta` to `upstream/beta`, merge `beta` into `main` (`--no-ff`), resolve
  conflicts keeping both sides' intent - our self-hosted workflows and our version line win, upstream's code
  changes are taken - then run the Python suites (`cd Server && uv run pytest tests/` and `tools/tests/`) and
  the downstream Unity checks before tagging. Keep our changes small and generic so they stay mergeable (and
  could go upstream); a hosted workflow upstream adds is deleted in the merge, never run, and so are upstream's tests of
  workflow features this fork does not run (coverage upload, release-notes sync).
- **No long path in the repository.** `uvx` checks the whole repository out under the user's cache, and Windows refuses a full
  path over 260 characters: `tools/tests/test_path_lengths.py` holds the limit. Upstream's `TestProjects/AssetStoreUploads`
  broke it and is left out here: a merge from `beta` keeps it deleted.
- **Versions stay ahead of upstream's line**: a release here is `v<upstream major.minor + ours>` (10.4.0 follows
  upstream 10.3.x), set in `MCPForUnity/package.json`, `manifest.json`, `Server/pyproject.toml` and `uv.lock`
  together.
- **TODO.md** lists what this fork specifically supports for our use; keep it public-safe per the first rule.
