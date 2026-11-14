#!/usr/bin/env bash
# Sourced by VPS operators after changing to the deploy directory.
release_state=.release-state

lock_release() {
  (umask 077; mkdir -p "$release_state")
  exec 9>>"$release_state/lock"
  if ! flock -w 120 9; then
    echo "Another CoffeePeek production operation holds the release lock." >&2
    return 1
  fi
}

require_no_pending_release() {
  if [[ -e "$release_state/pending" ]]; then
    echo "An unfinished CI deployment requires recovery. See deploy/.release-state/journal." >&2
    return 1
  fi
}

release_checkpoint() {
  printf '%s %s\n' "$(date -u +%FT%TZ)" "$*" >> "$release_state/journal"
}
