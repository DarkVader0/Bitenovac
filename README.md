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

## Adding a project

### What you don't have to worry about

Once a project is in the repository, the scaffolding handles the rest:

- **Build and test:** the pull request pipeline builds and tests every project in Debug and Release,
  on the self-hosted runners, with a build cache. You don't write any workflow.
- **Quality gate:** every test project must reach 100% line and branch coverage before it merges.
- **Shared settings:** the language version, nullable reference types, warnings as errors, code
  analysis and central package versions come from `Directory.Build.props`. Libraries are built for
  Native AOT.
- **Drops:** every 12 hours the Official build publishes the apps and packs the packages, with a
  version and a SHA-256 for each.
- **Deployment:** packages go to NuGet, and the web app goes to staging and then to GitHub Pages.
  Every deployment is checked and recorded, and staging rolls back on a failed check.

### What is supported

- **.NET projects only**, with xUnit v3 tests on Microsoft.Testing.Platform. If your project is in
  another language or stack, or needs another deployment target, get in touch first.
- **Apps:** any executable. An app with a `wwwroot/index.html` is deployed as the web app. Set
  `<IsPublishable>false</IsPublishable>` to build it without publishing it.
- **Packages:** any project with `<IsPackable>true</IsPackable>` is packed into the drop and can go to
  NuGet.

### Where things go

| What | Where |
| --- | --- |
| A library or app | `src/<Area>/<Project>/<Project>.csproj` |
| Its tests | `tests/<Area>/<Project>.Unit.Tests/<Project>.Unit.Tests.csproj`, mirroring the path under `src/` |
| Shared settings | `Directory.Build.props` and `Directory.Build.targets`, at the root |
| Central package versions | `Directory.Packages.props`, at the root |

A test project is recognised by its name: a project whose name ends in `.Tests` is a test project.

### A new project

1. Create the library or app under `src/<Area>/<Project>`.
2. Create its test project under `tests/<Area>/<Project>.Unit.Tests` with the same shape as an
   existing one. This is the minimum:

   ```xml
   <Project Sdk="Microsoft.NET.Sdk">

       <PropertyGroup>
           <RootNamespace><Project>.Unit.Tests</RootNamespace>
       </PropertyGroup>

       <ItemGroup>
           <Using Include="Xunit"/>
       </ItemGroup>

       <ItemGroup>
           <PackageReference Include="xunit.v3.mtp-v2"/>
       </ItemGroup>

       <ItemGroup>
           <ProjectReference Include="..\..\..\src\<Area>\<Project>\<Project>.csproj"/>
       </ItemGroup>

   </Project>
   ```

3. Add both projects to the solution so your IDE shows them: `dotnet sln Bitenovac-Decompression.slnx add <path to the .csproj>`.
   The pipeline finds every project in the repository without it.
4. Run `dotnet test` on the test project, and make sure line and branch coverage are 100%.
5. Open a pull request. The pipeline picks the project up on its own. Do not edit the workflows.

### An existing project

1. Move it under `src/<Area>/<Project>`, and its tests under `tests/<Area>/<Project>.Unit.Tests`.
2. Make it build with the shared settings. Fix the warnings; never suppress them.
3. Move its package versions into `Directory.Packages.props`. Never edit `packages.lock.json` by hand.
4. Bring its tests to 100% line and branch coverage.
5. Do not hardcode a target framework. The framework comes from `Directory.Build.props`.
6. Open a pull request. Nothing is cached for the project yet, so its first run builds it in full.

To leave a project out of the pipeline, set `RemoteBuildToolSkip` to `true`. Use it only for a project
that cannot build in CI, and agree it with the maintainers first.

### Anything else

If you need another language, another platform, another deployment target or a change to the pipeline,
get in touch with the maintainers by opening an issue on the repository before you start.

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
