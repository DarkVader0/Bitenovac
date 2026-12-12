# Copilot instructions

Read `AGENTS.md` at the repository root before changing code. It is the full set of instructions for this repository: what each part does, the repository map, how to build and test, the CI and coverage gate, the coding rules and the conventions.

The rules most often broken:

- Every test project must reach 100% line and branch coverage. CI enforces it.
- Write a comment only where the reason is not obvious. Workflows and Dockerfiles carry no comments, and test code carries none except XML summaries and the Arrange, Act and Assert markers.
- Never hardcode a target framework. Never change `global.json`, `nuget.config` or `packages.lock.json` by hand.
- Do not change workflow timeouts without asking.
- Commits and pull requests carry no AI attribution.
