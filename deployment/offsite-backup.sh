#!/bin/sh
# Copies the database dumps in /backups to a restic repository in an S3-compatible
# bucket (Cloudflare R2). restic encrypts before upload, so the bucket holds only ciphertext.
# Runs inside the db-offsite container; the repository and credentials come from the
# RESTIC_* and AWS_* environment variables.
#
# Each loop: backup, then forget (retention). On Sundays the forget also prunes and a
# subset of the stored data is read back and verified. The status file is what the
# container's health check looks at: it is removed when a backup or check fails.

STATUS_FILE=/tmp/offsite-ok
FIRST_DELAY="${OFFSITE_FIRST_DELAY:-3600}"
INTERVAL="${OFFSITE_INTERVAL:-86400}"
KEEP="--keep-daily 7 --keep-weekly 4 --keep-monthly 6"

log() { echo "$(date -u +%Y-%m-%dT%H:%M:%SZ) $*"; }

fail() {
  rm -f "$STATUS_FILE"
  log "FAILED: $*"
}

run_once() {
  if ! restic cat config >/dev/null 2>&1; then
    log "No repository found, initialising"
    restic init || { fail "restic init"; return; }
  fi

  restic backup /backups --host menlo --tag db || { fail "restic backup"; return; }

  # Bucket lock rules can refuse deleting objects that are still locked. That is
  # logged and retried on the next loop; it does not mark the service unhealthy
  if [ "$(date +%u)" = 7 ]; then
    restic forget $KEEP --prune || log "WARNING: restic forget --prune did not finish; it is retried next week"
    restic check --read-data-subset=5% || { fail "restic check"; return; }
  else
    restic forget $KEEP || log "WARNING: restic forget did not finish; it is retried tomorrow"
  fi

  touch "$STATUS_FILE"
  log "Off-VM backup finished"
}

trap 'exit 0' TERM INT

touch "$STATUS_FILE"
log "Waiting ${FIRST_DELAY}s so a dump exists before the first upload"
sleep "$FIRST_DELAY" &
wait $!

while true; do
  run_once
  sleep "$INTERVAL" &
  wait $!
done
