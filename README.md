# Bitenovac

Bitenovac is a monorepo that gives every project the same scaffolding for CI/CD and deployment. Each
change is built and tested the same way on self-hosted runners and must pass a coverage gate before
it merges. Each drop is validated, deployed to staging and checked before it is promoted, and every
deployment is recorded and can be rolled back.

## Parts

| Part | Folder | What it does |
| --- | --- | --- |
| Decompression algorithms | `src/DecompressionAlgorithms` | The dive algorithms, including the Bühlmann ZHL-16C model. |
| Planner | `src/DecompressionCalculator` | The model, the export, and the planner web app. |
| RemoteBuildTool | `src/RemoteBuildTool` | Runs the pull request pipeline on the self-hosted runners and keeps their build cache. |
| RemoteDeployTool | `src/RemoteDeployTool` | Deploys drops to NuGet, GitHub Pages, Cloudflare Pages staging and GitHub releases. |
| RemoteTools | `src/RemoteTools` | The libraries RemoteBuildTool and RemoteDeployTool share. |

## Getting started

Windows:

```powershell
./init.ps1
```

Linux, WSL or macOS:

```bash
./init.sh
```

Both install what is missing and restore packages. Then build and test:

```bash
dotnet build Bitenovac-Decompression.slnx
dotnet test tests/DecompressionAlgorithms/Bitenovac.DecompressionAlgorithms.Core.Unit.Tests/Bitenovac.DecompressionAlgorithms.Core.Unit.Tests.csproj
```

To run the pull request pipeline locally, in the same image the runners use, run `docker/ci-local.sh`
on a Linux machine with Docker.

## How the pipeline works

- Every pull request runs `.github/workflows/pr.yml` on the self-hosted runners. It must pass the
  coverage gate, which requires 100% line and branch coverage in every test project.
- The Official workflow builds every project in Release every 12 hours and on demand, and writes a
  drop: the packages, the apps, the RemoteBuildTool tools and the runner installer.
- RemoteDeployTool deploys a drop: packages to NuGet, the web app to Cloudflare Pages staging and then
  to GitHub Pages, and the runner installer to a GitHub release. Each deployment is recorded.

## Documentation

- [`AGENTS.md`](AGENTS.md): instructions for coding agents, with the repository map, the build and
  test commands, the CI and coverage rules, and the coding conventions. `CLAUDE.md` and
  `.github/copilot-instructions.md` point to it.
- [`docs/Local_RemoteBuildTool_Setup.md`](docs/Local_RemoteBuildTool_Setup.md): setting up a runner
  machine, daily operation, updates and removal.
- [`src/RemoteBuildTool/Bitenovac.RemoteBuildTool/README.md`](src/RemoteBuildTool/Bitenovac.RemoteBuildTool/README.md):
  RemoteBuildTool commands, settings and the workflows that use it.
- [`src/RemoteBuildTool/Bitenovac.RemoteBuildTool.Service/README.md`](src/RemoteBuildTool/Bitenovac.RemoteBuildTool.Service/README.md):
  the RemoteBuildTool service.
- [`src/RemoteDeployTool/Bitenovac.RemoteDeployTool/README.md`](src/RemoteDeployTool/Bitenovac.RemoteDeployTool/README.md):
  RemoteDeployTool commands and targets.
- [`docs/reference-scenarios/`](docs/reference-scenarios): the domain reference for the dive scenarios.

## License

See [LICENSE](LICENSE).
