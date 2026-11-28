#!/usr/bin/env bash
# Run only after the release process has exited and released its deployment lock.
set -euo pipefail
set +x
if [[ "$(id -u)" != "0" ]]; then echo "Root is required to install the host lifecycle unit." >&2; exit 1; fi
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
if [[ "$DEPLOY_DIR" != "/opt/coffeepeek/deploy" ]]; then
  echo "The production lifecycle unit requires /opt/coffeepeek/deploy." >&2
  exit 1
fi
install -m 0644 "${DEPLOY_DIR}/systemd/coffeepeek-stack.service" /etc/systemd/system/coffeepeek-stack.service
systemctl daemon-reload
systemctl enable coffeepeek-stack.service
systemctl start coffeepeek-stack.service
systemctl is-active --quiet coffeepeek-stack.service
