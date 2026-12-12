#!/usr/bin/env bash
#
# Installs the timer that deploys pending drops to staging on this machine: every 15 minutes it runs
# RemoteDeployTool auto, which deploys the drops Official left waiting and checks staging serves them.
#
# Usage, from a checkout of the repository, on the runner host:
#   sudo bash deploy/install-auto-timer.sh
#
# The timer runs as the account the runner agents use, so it needs no root at run time. The files
# it runs are copied to /opt/bitenovac-deploy, root-owned, so the account cannot change them.
#
# The secrets stay in /etc/bitenovac/deploy.env, which this script does not create. Put the lines
# there yourself, with CLOUDFLARE_API_TOKEN, CLOUDFLARE_ACCOUNT_ID and REMOTEDEPLOYTOOL_STAGING_URL:
#   sudo install -m 0600 -o ci-runner -g ci-runner /dev/null /etc/bitenovac/deploy.env
#   sudoedit /etc/bitenovac/deploy.env

set -euo pipefail

readonly REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
readonly INSTALL_ROOT=/opt/bitenovac-deploy
readonly ENVIRONMENT_FILE=/etc/bitenovac/deploy.env
readonly SERVICE=bitenovac-auto-staging
readonly RUN_AS=ci-runner

fail() { printf '\nerror: %s\n' "$*" >&2; exit 1; }

[[ "${EUID}" -eq 0 ]] || fail "Run this with sudo. It installs a systemd service and timer."
id "${RUN_AS}" > /dev/null 2>&1 || fail "The account ${RUN_AS} does not exist. Run runner/setup-runner.sh first."
[[ -f "${ENVIRONMENT_FILE}" ]] || fail "${ENVIRONMENT_FILE} does not exist. Create it first, as the header of this script shows."

for name in CLOUDFLARE_API_TOKEN CLOUDFLARE_ACCOUNT_ID REMOTEDEPLOYTOOL_STAGING_URL; do
    grep -q "^${name}=." "${ENVIRONMENT_FILE}" || fail "${ENVIRONMENT_FILE} does not set ${name}."
done

rm -rf "${INSTALL_ROOT}"
install -d -m 0755 "${INSTALL_ROOT}/deploy" "${INSTALL_ROOT}/runner/lib"
cp -r "${REPO_ROOT}/deploy/." "${INSTALL_ROOT}/deploy/"
install -m 0644 "${REPO_ROOT}/runner/lib/common.sh" "${INSTALL_ROOT}/runner/lib/common.sh"
install -m 0644 "${REPO_ROOT}/global.json" "${INSTALL_ROOT}/global.json"

cat > "/etc/systemd/system/${SERVICE}.service" <<UNIT
[Unit]
Description=Deploy pending Official drops to staging
Wants=docker.service
After=docker.service network-online.target

[Service]
Type=oneshot
User=${RUN_AS}
EnvironmentFile=${ENVIRONMENT_FILE}
ExecStart=/usr/bin/flock -n /run/${SERVICE}.lock /bin/bash ${INSTALL_ROOT}/deploy/remotedeploytool.sh auto
UNIT

cat > "/etc/systemd/system/${SERVICE}.timer" <<UNIT
[Unit]
Description=Deploy pending Official drops to staging every 15 minutes

[Timer]
OnBootSec=5min
OnUnitActiveSec=15min
Persistent=true

[Install]
WantedBy=timers.target
UNIT

systemctl daemon-reload
systemctl enable --now "${SERVICE}.timer" > /dev/null

printf '==> Installed %s: runs every 15 minutes as %s.\n' "${SERVICE}.timer" "${RUN_AS}"
printf 'Check it with: systemctl list-timers %s.timer\n' "${SERVICE}"
printf 'Follow it with: journalctl -u %s.service -f\n' "${SERVICE}"
