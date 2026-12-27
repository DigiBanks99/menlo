#!/bin/sh
# Copies the database dumps in /backups to a restic repository in an S3-compatible
# bucket (Cloudflare R2). restic encrypts before upload, so the bucket holds only ciphertext.
# Runs inside the db-offsite container; the repository and credentials come from the
# RESTIC_* and AWS_* environment variables.
#
# Each loop: clear leftover locks, backup, then forget (retention). On Sundays the forget
# also prunes and a subset of the stored data is read back and verified. The status file is
# what the container's health check looks at: it is removed when a run fails.

STATUS_FILE=/tmp/offsite-ok
FIRST_DELAY="${OFFSITE_FIRST_DELAY:-3600}"
INTERVAL="${OFFSITE_INTERVAL:-86400}"
RETRY_DELAY="${OFFSITE_RETRY_DELAY:-3600}"
CLEANUP_LIMIT="${OFFSITE_CLEANUP_LIMIT:-600}"
MAX_DUMP_AGE_MINUTES=2880
# Longer than the bucket's 30-day lock rules, so forget never removes a locked snapshot
KEEP="--keep-within 35d --keep-monthly 6"

log() { echo "$(date -u +%Y-%m-%dT%H:%M:%SZ) $*"; }

fail() {
  rm -f "$STATUS_FILE"
  log "FAILED: $*"
  return 1
}

find_dumps() { find /backups -type f -name '*.sql.gz' -size +0 "$@"; }

open_repository() {
  restic cat config --no-lock >/dev/null
  case $? in
    0) ;;
    # 10 is restic's exit code for "repository does not exist"
    10) log "No repository found, initialising"; restic init || return 1 ;;
    *) return 1 ;;
  esac

  # A container stopped in the middle of a run leaves its lock behind, which blocks every
  # later run. This only removes locks whose process is gone.
  restic unlock
}

# restic retries for a long time when the bucket refuses to delete a locked object
forget() { timeout -s INT -k 30 "$CLEANUP_LIMIT" restic forget $KEEP "$@"; }

run_once() {
  [ -n "$(find_dumps)" ] || { fail "no database dump in /backups"; return 1; }

  open_repository || { fail "opening the restic repository"; return 1; }

  # Unchanged dumps add no snapshot, so retries and deploys do not pile them up
  restic backup /backups --host menlo --tag db --skip-if-unchanged || { fail "restic backup"; return 1; }

  [ -n "$(find_dumps -mmin "-$MAX_DUMP_AGE_MINUTES")" ] || { fail "the newest database dump is over 48 hours old"; return 1; }

  # A cleanup that does not finish leaves the backups intact, so the service stays healthy
  if [ "$(date +%u)" = 7 ]; then
    forget --prune || log "WARNING: restic forget --prune did not finish; it is retried next week"
    restic check --read-data-subset=5% || { fail "restic check"; return 1; }
  else
    forget || log "WARNING: restic forget did not finish; it is retried tomorrow"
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
  if run_once; then
    sleep "$INTERVAL" &
  else
    log "Trying again in ${RETRY_DELAY}s"
    sleep "$RETRY_DELAY" &
  fi
  wait $!
done
