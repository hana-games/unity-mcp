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
  remain: `python-tests.yml` and `release.yml` (manual, from `main`: it releases the version committed in
  `MCPForUnity/package.json` as tag `v<version>`). The Unity-editor workflows (compile check, unity tests, e2e
  bridge) need x64 Unity images, so those suites run locally; upstream's docs, stats and beta workflows are
  removed here and disabled in the repository settings, so `beta`'s copies never run either.
- **TODO.md** lists what this fork specifically supports for our use; keep it public-safe per the first rule.
