#!/usr/bin/env bash
set -euo pipefail
umask 077

: "${VPS_HOST:?VPS_HOST is required}"
: "${VPS_SSH_KNOWN_HOSTS:?Set the independently verified VPS known_hosts entry}"
mkdir -p ~/.ssh
printf '%s\n' "$VPS_SSH_KNOWN_HOSTS" > ~/.ssh/coffeepeek_known_hosts
if ! ssh-keygen -F "$VPS_HOST" -f ~/.ssh/coffeepeek_known_hosts >/dev/null; then
  echo "The pinned known_hosts file has no entry for VPS_HOST." >&2
  exit 1
fi
