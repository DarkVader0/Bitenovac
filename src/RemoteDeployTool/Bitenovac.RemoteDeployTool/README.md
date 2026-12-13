# RemoteDeployTool

Deploys what a release drop holds.

A [RemoteBuildTool](../../RemoteBuildTool/Bitenovac.RemoteBuildTool/README.md) release
drops its apps and packages into a directory of its own, named by the release, such as
`2026.10.07.001`, and writes a `manifest.json` there that lists each app and package with a
SHA-256 of its content. RemoteDeployTool reads those manifests.

It says which drops there are, what one holds, and what changed between two, and pushes a drop's
packages to a NuGet feed.

```
remotedeploytool drops                  every drop, newest first
remotedeploytool show [drop]            what a drop holds; the newest when none is named
remotedeploytool changes <from> [to]    what differs from one drop to another, the newest by default
remotedeploytool manifest [--drop <drop>]                describe a drop again, after something was added to it
remotedeploytool nuget <package>... [--drop <drop>] [--same-version]
remotedeploytool pages <app> <site> [--drop <drop> | --from <target>]
remotedeploytool cloudflare <app> --project <name> [--branch <branch>] [--drop <drop>]
remotedeploytool pending <drop>                          mark a drop as waiting for staging
remotedeploytool auto [drop]                             deploy the drops waiting for staging, check them, roll back on failure
remotedeploytool release-bundle <name> [--drop <drop>]   release a drop's bundle <name> (runner, deploy) on GitHub
remotedeploytool release-bundles [--drop <drop>]         release every bundle of a drop that has no release yet
remotedeploytool status
remotedeploytool record <target> <artifact> [--drop <drop>] [--failed <reason>]
```

`changes` goes by the fingerprint RemoteBuildTool gives each project, which changes only when what
the project is built from does, so it lists what a deploy of the newer drop would have to deploy.

## Where it runs

RemoteDeployTool is released as `bitenovac-deploy-<version>`, where the version is its
`<VersionPrefix>`, and the runner image holds it at `/opt/remotedeploytool/remotedeploytool`. Every
deploy workflow runs that copy, through `deploy/remotedeploytool.sh`, against the drops on the
machine. No deploy runs the RemoteDeployTool a drop holds, so the version that deploys a drop is the one the image
holds, not the one that built it. `remotedeploytool --version` prints the version it is.

## Pushing packages

`nuget` pushes the packages named by id, or by a prefix ending in `.*`, from the newest drop or the
one `--drop` names. It checks them all before it pushes any:

- A version that starts with a year is the drop's date, given to a project with no version of its
  own. A feed never deletes a version, and that one would outrank every real one, so it is refused.
- With `--same-version`, the packages must share one version, as a tool and its service must.

A package the feed already has is skipped, so a push that stopped part way can be run again. A push
in which the feed already has every package fails, so a version that was not raised fails loudly.

## Preparing a GitHub Pages site

`pages` writes a drop's published web app into an empty or missing directory, ready to upload as a
GitHub Pages site, for a site served from the root of its domain:

- The app's `wwwroot` becomes the site, without the precompressed `.br` and `.gz` copies: Pages
  compresses on its own and would serve them only as downloads.
- `404.html` is a copy of `index.html`, so a reloaded deep link reaches the app, which routes it.
- `.nojekyll` stops Pages running Jekyll, which would drop `_framework`.

## Staging on Cloudflare Pages, and promoting

`cloudflare` deploys a drop's web app to a branch of a Cloudflare Pages project, `main` by
default, with Wrangler 4.155.0. It uploads the very site `pages` prepares, so what staging serves is
what production will. It needs Node 22.12 or later for `npx`, and `CLOUDFLARE_API_TOKEN`, a token
that may edit Cloudflare Pages, and `CLOUDFLARE_ACCOUNT_ID`. The project must exist; the deployment
is recorded in the ledger as `cloudflare-pages:<project>/<branch>`.

`pages <app> <site> --from <target>` prepares the site from the drop the ledger says last went
through to that target, so promoting staging to production is

```
remotedeploytool pages Bitenovac.DecompressionCalculator.Web site --from cloudflare-pages:planner-staging/main
```

followed by publishing the site and recording it with `record github-pages`.

## Staging, and rolling back

`pending` marks a drop as waiting for staging. Official does this for every drop it makes, so a drop
is never lost when nothing was listening.

`auto` deploys the drops waiting for staging, oldest first, or the one named, to the staging project
(`planner-staging`, branch `main`). For each one:

1. It deploys the drop's web app with `cloudflare`.
2. It checks `REMOTEDEPLOYTOOL_STAGING_URL/drop.txt` and waits up to 90 seconds, polling every 10
   seconds, for the drop's version to appear. Cloudflare can take a moment to switch over, which is
   why the check waits.
3. If staging serves the version, the deployment is recorded as succeeded.
4. If it does not, or the deploy itself failed, the deployment is recorded as failed, and staging is
   rolled back to the last drop the ledger says staging served. That drop is deployed and checked the
   same way. A rollback that is not served is recorded as failed, and nothing else is tried.

A drop that fails is not retried: its pending mark is removed either way, so only a newer drop goes
to staging next. The command exits with one when any drop was not served.

The workflow that runs `auto` allows 8 minutes, so the check, the deploy and a rollback all fit. The
check's 90 seconds is a constant in the tool, not a setting.

## Pushing with the run's identity

`nuget` takes its key from `NUGET_API_KEY`. When that is not set, and the feed is nuget.org, it asks
nuget.org for a key in exchange for the GitHub Actions identity of the run: the run's
`ACTIONS_ID_TOKEN_REQUEST_URL` and `ACTIONS_ID_TOKEN_REQUEST_TOKEN`, which GitHub sets for a job with
`id-token: write`, and `NUGET_USER`, the NuGet user who created the trusted publishing policy. Nothing
stores the key. A feed that is not nuget.org still needs `NUGET_API_KEY`.

A refusal from either service is reported with the text of its reply, so the run log says why.

## The ledger

With `REMOTEDEPLOYTOOL_LEDGER_DIR` set, every deployment is recorded there as JSON lines, under
`deployment/date=<day>/`, the layout RemoteBuildTool's telemetry uses: one row per artifact, naming
the target, the drop and the commit it came from, the project's fingerprint, whether it went
through, when, on which machine and in which build.

- `nuget` records each package it pushed, and the one the feed refused. A version the feed already
  had is not recorded: this push did not put it there.
- `record` records a deployment made by something else, such as a workflow publishing a Pages site.
- `status` says where each artifact stands on each target, and for one whose last deployment failed,
  which drop last went through.

## Environment

| Variable | Default | Meaning |
|---|---|---|
| `REMOTEDEPLOYTOOL_DROP_ROOT` | `artifacts/official` | Where the drops are. |
| `REMOTEDEPLOYTOOL_NUGET_SOURCE` | nuget.org | Where packages are pushed: a feed URL or a directory. |
| `NUGET_API_KEY` | none | The feed's key; required for a feed on the web. |
| `REMOTEDEPLOYTOOL_LEDGER_DIR` | none | Where the ledger of deployments is kept; none is kept without it. |
| `REMOTEDEPLOYTOOL_MACHINE` | this machine's name | The machine the ledger names. |
| `CLOUDFLARE_API_TOKEN` | none | A token that may edit Cloudflare Pages; required by `cloudflare`. |
| `CLOUDFLARE_ACCOUNT_ID` | none | The Cloudflare account; required by `cloudflare`. |
| `REMOTEDEPLOYTOOL_STAGING_URL` | none | Where staging is served; `auto` checks `drop.txt` there. Required by `auto`. |
| `GITHUB_TOKEN` | none | A token that may create releases; required by `release-bundle` and `release-bundles`. |
| `GITHUB_REPOSITORY` | none | The repository releases are made in, as `owner/name`. |
| `NUGET_USER` | none | The NuGet user of the trusted publishing policy, for a run's identity. |
| `ACTIONS_ID_TOKEN_REQUEST_URL` | set by GitHub | The run's identity token request, for `nuget` on nuget.org. |
| `ACTIONS_ID_TOKEN_REQUEST_TOKEN` | set by GitHub | The bearer token of that request. |

## License

MIT. Source and issues:
[github.com/DarkVader0/Bitenovac](https://github.com/DarkVader0/Bitenovac/tree/master/src/RemoteDeployTool/Bitenovac.RemoteDeployTool).
