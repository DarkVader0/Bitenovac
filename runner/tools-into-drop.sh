#!/usr/bin/env bash
#
# Builds the runner bundle of an Official drop into <drop>/runner/, from the RemoteBuildTool tools the
# release published into <drop>/apps/. The Official workflow runs it for each drop it makes.
#
# Usage, on the runner host, from that checkout:
#   bash runner/tools-into-drop.sh [drop]
#
#   drop   The drop to bundle, for example 2026.10.11.001. Defaults to the newest one.
#
# The release publishes RemoteBuildTool, its service and RemoteDeployTool like every other application,
# each a single file in its own folder under apps/. This script copies the two RemoteBuildTool files out
# under the names the runner expects, and leaves the drop's own files where the release put them.

set -euo pipefail

readonly REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

source "${REPO_ROOT}/runner/lib/common.sh"

fail() { printf '\nerror: %s\n' "$*" >&2; exit 1; }

readonly DROP_PATTERN='^[0-9]{4}\.[0-9]{2}\.[0-9]{2}\.[0-9]{3}$'

drop="${1:-}"
[[ -z "${drop}" || "${drop}" =~ ${DROP_PATTERN} ]] || fail "'${drop}' is not a drop name. Drops are named yyyy.MM.dd.NNN."

sdk_version="$(sdk_version_in "${REPO_ROOT}")"
[[ -n "${sdk_version}" ]] || fail "Could not read the SDK version from global.json."

readonly IMAGE="bitenovac-remotebuildtool-runner:${sdk_version}"
docker image inspect "${IMAGE}" > /dev/null 2>&1 \
    || fail "The image ${IMAGE} is missing. Run runner/build-image.sh on this machine."

docker volume inspect "${OFFICIAL_VOLUME}" > /dev/null 2>&1 \
    || fail "The volume ${OFFICIAL_VOLUME} does not exist. Has Official run on this machine?"

docker run \
    --rm \
    --init \
    --user "$(id -u):$(id -g)" \
    --volume "${OFFICIAL_VOLUME}:/mnt/official" \
    --volume "${REPO_ROOT}:/repo" \
    --env "DROP=${drop}" \
    --env "EXPECTED_SHA=${GITHUB_SHA:-}" \
    --env HOME=/tmp \
    --entrypoint bash \
    "${IMAGE}" -c '
        set -euo pipefail
        fail() { printf "\nerror: %s\n" "$*" >&2; exit 1; }
        if [[ -z "${DROP}" ]]; then
            DROP="$(ls -1 /mnt/official | grep -E "^[0-9]{4}\.[0-9]{2}\.[0-9]{2}\.[0-9]{3}$" | sort | tail -n 1 || true)"
            [[ -n "${DROP}" ]] || fail "there are no drops on this machine."
        fi
        [[ -d "/mnt/official/${DROP}" ]] || fail "there is no drop ${DROP}."

        if [[ -n "${EXPECTED_SHA}" ]]; then
            built="$(sed -n "s/.*\"sha\": *\"\([0-9a-f]*\)\".*/\1/p" "/mnt/official/${DROP}/build-graph.json" | head -n 1)"
            [[ "${built}" == "${EXPECTED_SHA}" ]] \
                || fail "drop ${DROP} was built from ${built:-an unknown commit}; run this workflow on that commit, not ${EXPECTED_SHA}."
        fi

        apps="/mnt/official/${DROP}/apps"
        remotebuildtool="${apps}/Bitenovac.RemoteBuildTool"
        service="${apps}/Bitenovac.RemoteBuildTool.Service"
        [[ -x "${remotebuildtool}/Bitenovac.RemoteBuildTool" && -x "${service}/Bitenovac.RemoteBuildTool.Service" ]] \
            || fail "drop ${DROP} has no published RemoteBuildTool under apps/; the release did not publish it."

        tools="$(mktemp -d)"
        cp "${remotebuildtool}/Bitenovac.RemoteBuildTool" "${tools}/remotebuildtool"
        cp "${service}/Bitenovac.RemoteBuildTool.Service" "${tools}/remotebuildtool-service"
        for library in "${service}"/*.so; do
            if [[ -e "${library}" ]]; then cp "${library}" "${tools}/"; fi
        done

        cd /repo
        mkdir -p "/mnt/official/${DROP}/runner"
        bash runner/make-bundle.sh "${tools}" "/mnt/official/${DROP}/runner"
        REMOTEDEPLOYTOOL_DROP_ROOT=/mnt/official /opt/remotedeploytool/remotedeploytool manifest --drop "${DROP}" > /dev/null
        echo "Bundled the RemoteBuildTool tools into drop ${DROP}." >&2
    '
