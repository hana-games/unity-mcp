# Working agreement (this fork)

- **This repository is public.** Never reference internal or other projects in docs, TODO.md, code comments,
  commit messages or issues: no game titles, no private repository names, no credentials, no customer data.
  Speak generically ("downstream projects", "games built on this server").
- **Default branch is `main`** — we ship stable releases from it: pull requests target `main`, release
  tags are cut from `main`. `beta` is kept only as the upstream-tracking branch: follow improvements from
  `beta` and merge them into `main`; never release from `beta` here.
- **CI/CD is self-hosted only.** Every `runs-on` must be the self-hosted label set (`self-hosted`, `Linux`,
  `ARM64`, plus `Unity` for jobs that launch the editor) — never `ubuntu-latest` or any other GitHub-hosted
  runner. Edit the workflows *before* pushing: a push must never trigger a hosted runner. Keep the workflow
  set light (compile check, python tests, unity tests, e2e bridge, releases, docs).
- **TODO.md** lists what this fork specifically supports for our use; keep it public-safe per the first rule.
