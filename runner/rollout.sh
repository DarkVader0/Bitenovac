#!/usr/bin/env bash
#
# Rolls out the RemoteBuildTool release in <VersionPrefix> to the runner image. The image is built under
# its own tag, then health checked: each tool starts, and RemoteDeployTool reads an empty drop folder. The
# health check takes seconds and builds nothing. Then the current tag moves to the new image, and a failing
# check moves the tag back.
#
# Usage, on the runner host, from a checkout of the commit to roll out:
#   bash runner/rollout.sh [docker build options...]

set -euo pipefail

readonly REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

source "${REPO_ROOT}/runner/lib/common.sh"

fail() { printf '\nerror: %s\n' "$*" >&2; exit 1; }

sdk_version="$(sdk_version_in "${REPO_ROOT}")"
[[ -n "${sdk_version}" ]] || fail "Could not read the SDK version from global.json."

tool_version="$(tool_version_in "${REPO_ROOT}")"
[[ -n "${tool_version}" ]] || fail "Could not read <VersionPrefix> from src/RemoteBuildTool/Directory.Build.props."

readonly CANDIDATE="bitenovac-remotebuildtool-runner:${sdk_version}-${tool_version}"

bash "${REPO_ROOT}/runner/build-image.sh" "$@"

echo "==> Health check: ${CANDIDATE}"
health_drops="$(mktemp -d)"
trap 'rm -rf "${health_drops}"' EXIT
docker run --rm --entrypoint remotebuildtool "${CANDIDATE}" --version
docker run --rm --entrypoint remotebuildtool-service "${CANDIDATE}" --help > /dev/null
docker run --rm --entrypoint /opt/remotedeploytool/remotedeploytool "${CANDIDATE}" --version
docker run --rm --volume "${health_drops}:/mnt/official:ro" --env REMOTEDEPLOYTOOL_DROP_ROOT=/mnt/official \
    --entrypoint /opt/remotedeploytool/remotedeploytool "${CANDIDATE}" drops

echo "==> Promoting ${CANDIDATE}"
bash "${REPO_ROOT}/runner/images.sh" promote "${CANDIDATE}"

if ! bash "${REPO_ROOT}/runner/images.sh" check; then
    echo "==> The promoted image failed its check; reverting" >&2
    bash "${REPO_ROOT}/runner/images.sh" revert
    if [[ -r /etc/remotebuildtool/.env ]]; then
        bash "${REPO_ROOT}/runner/service.sh" start
    fi
    fail "${CANDIDATE} was rolled back; the previous image is current again."
fi

if [[ -r /etc/remotebuildtool/.env ]]; then
    bash "${REPO_ROOT}/runner/service.sh" start
fi

echo "Rolled out ${CANDIDATE}."
