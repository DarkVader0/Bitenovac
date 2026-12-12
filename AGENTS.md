# Agent instructions

Every coding agent that works in this repository reads this file: Claude Code (through `CLAUDE.md`),
GitHub Copilot (coding agent and chat), and any other. When a rule changes, change it here and
nowhere else.

## What this repository is

Bitenovac plans technical dives. It holds the decompression algorithms, the planner web app built on
them, and the pipeline that builds, tests and ships both.

- **DecompressionAlgorithms** (`src/DecompressionAlgorithms`): the dive algorithms, the Bühlmann ZHL-16C model, units and benchmarks.
- **DecompressionCalculator** (`src/DecompressionCalculator`): the model, the export, and the Blazor WebAssembly planner web app.
- **RemoteBuildTool** (RBT, `src/RemoteBuildTool`): runs the pull request pipeline and keeps the build cache on the self-hosted runners.
- **RemoteDeployTool** (RDT, `src/RemoteDeployTool`): deploys drops to NuGet, GitHub Pages, Cloudflare Pages staging and GitHub releases, and records each deployment.
- **RemoteTools** (`src/RemoteTools`): the libraries RBT and RDT share: drop manifest, hosting and common types.

## Repository map

| Path | What it holds |
| --- | --- |
| `src/` | The projects, grouped as above. Each folder may hold its own `Directory.Build.props`. |
| `tests/` | Test projects, mirroring `src/` (`tests/RemoteDeployTool/...` tests `src/RemoteDeployTool/...`). |
| `runner/` | The self-hosted runner: `setup-runner.sh` installs it, `build-image.sh` builds the CI image, `in-container.sh` runs one RBT command in a fresh container, `service.sh` controls the RBT service, `rollout.sh` and `images.sh` roll the image out and revert it, `make-bundle.sh` packs the runner installer. |
| `deploy/` | `remotedeploytool.sh`, the wrapper that runs RDT in its container on the runner host. |
| `docker/` | The CI image (`ci-runner.Dockerfile`), its container entrypoint, and `ci-local.sh`, which runs the pull request pipeline on a developer machine. |
| `docs/` | `Local_RemoteBuildTool_Setup.md`, the runner setup and operations guide, and `reference-scenarios/`, the domain reference. |
| `.github/workflows/` | The GitHub Actions workflows. `pr.yml` is the pull request pipeline; `official.yml` builds drops; the `deploy-*` and `roll_out_runner.yml` workflows deploy and roll out. |
| `Directory.Build.props` | Shared settings: language version, nullable, the target framework, and the coverage gate. |
| `Directory.Build.targets` | Shared build targets, including the Native AOT setting for libraries. |
| `Directory.Packages.props` | Central package versions. |
| `global.json` | The .NET SDK version. |
| `nuget.config` | Package sources. |
| `remotebuildtool.json` | Settings for the RBT service. |
| `init.sh`, `init.ps1` | Bootstrap for a developer machine. |
| `sandbox/` | Git-ignored scratch space. Nothing there is part of the product. |

## Setting up and building

- Bootstrap a machine: `./init.sh` on Linux, WSL or macOS, or `./init.ps1` on Windows. Both install what is missing and restore packages; `--check` reports what is missing and changes nothing.
- Build from the repository root: `dotnet build Bitenovac-Decompression.slnx`, or a single project.
- Test a project from the repository root: `dotnet test <path to the .csproj>`. Tests run on Microsoft.Testing.Platform, not VSTest. "No test projects were found" usually means the path did not resolve.
- Run the whole pull request pipeline on a Linux machine with Docker: `docker/ci-local.sh`. It runs in the same image as the self-hosted runner and pushes nothing.

## CI and the coverage gate

- Every pull request runs `pr.yml`: a plan step, then debug and release builds, then debug and release tests. A final `PR` job fails unless every required job succeeded. The `PR` check is the one to require.
- The jobs run on the self-hosted runners (`self-hosted, linux, x64, bitenovac`), each step through `runner/in-container.sh`, in a fresh container.
- **Coverage gate:** every test project must reach 100% line and branch coverage. The thresholds are `MinimumLineCoverage` and `MinimumBranchCoverage` in `Directory.Build.props`. Test projects are excluded from their own coverage. The CI debug test step (`runner/in-container.sh test Debug`) is the authoritative gate. A local `dotnet test` is a first check, not the gate.
- RemoteBuildTool is not built from the checkout. CI runs the release installed in the runner image, so a pull request cannot change the tool that judges it.
- The Official workflow (`official.yml`) runs every 12 hours and on demand. It builds every project from scratch in Release and writes a drop. Its two-minute job limit must stay.
- Workflow timeouts are deliberate. Do not raise or change them without asking the maintainer.

## Coding rules

- Make only high confidence suggestions when reviewing code changes.
- Always use the latest version of C#.
- Never change `global.json` unless explicitly asked to.
- Never change `nuget.config` unless explicitly asked to.
- Never change `packages.lock.json` by hand; restore rewrites it.
- Keep model-specific parameters out of the Core library. Anything computable from the expanded profile and the equipment alone belongs in `Core/Calculations` and is shared by every model.
- Libraries must stay Native AOT compatible. `Directory.Build.targets` sets `IsAotCompatible` for every project that builds as a class library (`IsLibrary`); fix its trim and AOT warnings, never suppress them.
- Never hardcode a target framework (such as `net10.0`) in code, project files or test paths. The framework comes from `RepositoryTargetFramework` in `Directory.Build.props`.

### Formatting

- Apply the code-formatting style defined in `.editorconfig`.
- Prefer file-scoped namespace declarations and single-line using directives.
- Insert a newline before the opening curly brace of any code block (after `if`, `for`, `while`, `foreach`, `using`, `try`, and so on).
- Use pattern matching and switch expressions wherever possible.
- Use `nameof` instead of string literals when referring to member names.
- Every public API needs an XML doc comment, including an `<exception>` entry for anything the member throws. Library projects fail the build without them.
- Warnings are errors. Do not suppress a warning to make a build pass.

### Nullable reference types

- Declare variables non-nullable, and check for `null` at entry points.
- Always use `is null` or `is not null` instead of `== null` or `!= null`.
- Trust the C# null annotations and don't add null checks when the type system says a value cannot be null.

### Immutability

- Prefer immutable types. Validate arguments in the constructor and throw there.
- Copy any incoming collection so later mutation of the caller's list cannot be observed.
- Report expected planning outcomes through result types and flags, not exceptions. See `DecoPlan.IsValid` and `ReserveGasResult.AllSatisfied`.

### Testing

- Use xUnit SDK v3.
- Emit "Arrange", "Act" and "Assert" comments in every test, even when a section is empty.
- Name tests `Member_ShouldExpectation_WhenCondition`.
- Test classes are `sealed`, named `<TypeUnderTest>Tests`, and live flat in the test project.
- Compare doubles with `Assert.Equal(expected, actual, precision)` and a `private const int Precision` on the class.
- Use `TestFactory` for shared inputs. Do not mock; write a private fake in the test file.
- Derive expected values from the documented formula, never by pasting what the code returned.
- Test code carries no comments except XML summaries and the Arrange, Act and Assert markers.

## Conventions

- **Branches:** `dev/<github-login>/<topic>`. Work on one branch at a time. Do not stack branches unless asked.
- **Worktrees:** do not create git worktrees or extra folders for a branch. Before switching branches, ask the human to commit.
- **Commits and pull requests:** carry no AI attribution. No `Co-Authored-By` lines naming an AI, and no "generated with" footer.
- **Comments:** write one only where the reason is not obvious from the code, and keep it next to that code. No narration of other files, and no comment that restates the next line.
- **YAML and Dockerfiles:** workflows and Dockerfiles carry no comments.
- **Secrets:** never print a token, key or password, and never put one on a command line. Pass secrets through the environment.
- **Pull requests:** describe what changed and why, and say what was verified and what was not, including anything that could not be run here.
