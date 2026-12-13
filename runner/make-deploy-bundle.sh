#!/usr/bin/env bash
#
# Packs the RemoteDeployTool executable of an Official drop into bitenovac-deploy-<version>.tar.gz,
# with a SHA-256 file beside it. The archive holds runner/deploy-tools/remotedeploytool, the path the
# runner image is built from, and <version> is <VersionPrefix> in src/RemoteDeployTool's
# Directory.Build.props.
#
# Usage, on the runner host, from a checkout:
#   bash runner/make-deploy-bundle.sh [--drop [DROP]] [output directory]
#
#   --drop [DROP]     The drop to take the executable from, for example 2026.10.11.001. Without a name,
#                     the newest drop.
#   output directory  Defaults to the current directory.

set -euo pipefail

readonly REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

source "${REPO_ROOT}/runner/lib/common.sh"

fail() { printf '\nerror: %s\n' "$*" >&2; exit 1; }

readonly DROP_PATTERN='^[0-9]{4}\.[0-9]{2}\.[0-9]{2}\.[0-9]{3}$'

drop=""
output="."
while [[ $# -gt 0 ]]; do
    case "$1" in
        --drop)
            shift
            if [[ "${1:-}" =~ ${DROP_PATTERN} ]]; then
                drop="$1"
                shift
            fi
            ;;
        *) output="$1"; shift ;;
    esac
done

[[ -d "${output}" ]] || fail "${output} is not a directory."
[[ -z "${drop}" || "${drop}" =~ ${DROP_PATTERN} ]] || fail "'${drop}' is not a drop name. Drops are named yyyy.MM.dd.NNN."

sdk_version="$(sdk_version_in "${REPO_ROOT}")"
[[ -n "${sdk_version}" ]] || fail "Could not read the SDK version from global.json."

version="$(deploy_version_in "${REPO_ROOT}")"
[[ -n "${version}" ]] || fail "Could not read <VersionPrefix> from src/RemoteDeployTool/Directory.Build.props."

readonly IMAGE="bitenovac-remotebuildtool-runner:${sdk_version}"
docker image inspect "${IMAGE}" > /dev/null 2>&1 \
    || fail "The image ${IMAGE} is missing. Run runner/build-image.sh on this machine."
docker volume inspect "${OFFICIAL_VOLUME}" > /dev/null 2>&1 \
    || fail "The volume ${OFFICIAL_VOLUME} does not exist. Has Official run on this machine?"

stage="$(mktemp -d)"
trap 'rm -rf "${stage}"' EXIT
mkdir -p "${stage}/runner/deploy-tools"

docker run \
    --rm \
    --user "$(id -u):$(id -g)" \
    --volume "${OFFICIAL_VOLUME}:/mnt/official:ro" \
    --volume "${stage}:/stage" \
    --env "DROP=${drop}" \
    --entrypoint bash \
    "${IMAGE}" -c '
        set -euo pipefail
        if [[ -z "${DROP}" ]]; then
            DROP="$(ls -1 /mnt/official | grep -E "^[0-9]{4}\.[0-9]{2}\.[0-9]{2}\.[0-9]{3}$" | sort | tail -n 1 || true)"
            [[ -n "${DROP}" ]] || { echo "error: there are no drops on this machine." >&2; exit 1; }
        fi
        tool="/mnt/official/${DROP}/apps/Bitenovac.RemoteDeployTool/Bitenovac.RemoteDeployTool"
        [[ -x "${tool}" ]] || { echo "error: drop ${DROP} has no published RemoteDeployTool under apps/." >&2; exit 1; }
        echo "Taking RemoteDeployTool from drop ${DROP}" >&2
        cp "${tool}" /stage/runner/deploy-tools/remotedeploytool
    '

chmod +x "${stage}/runner/deploy-tools/remotedeploytool"

name="bitenovac-deploy-${version}"
tar -czf "${output}/${name}.tar.gz" -C "${stage}" runner/deploy-tools
(cd "${output}" && sha256sum "${name}.tar.gz" > "${name}.tar.gz.sha256")

printf 'Wrote %s/%s.tar.gz and its .sha256\n' "${output}" "${name}"
