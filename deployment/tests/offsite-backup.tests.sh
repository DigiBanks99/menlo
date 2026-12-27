#!/bin/sh
# Black-box tests for deployment/offsite-backup.sh with the real restic and a local repository.
# Run from the repo root, with docker or podman:
#   docker run --rm -v "$PWD/deployment:/deployment:ro" --entrypoint sh restic/restic:0.18.1 /deployment/tests/offsite-backup.tests.sh
set -u

real_restic="$(command -v restic)"
export RESTIC_PASSWORD=test OFFSITE_FIRST_DELAY=0 OFFSITE_CLEANUP_LIMIT=2
passes=0
failures=0
n=0

ok() {
  if [ "$2" -eq 0 ]; then passes=$((passes + 1)); echo "ok   $1"
  else failures=$((failures + 1)); echo "FAIL $1"; sed 's/^/     | /' "$log"; fi
}

# A new repository location, no dumps and no fake commands
scenario() {
  n=$((n + 1))
  export RESTIC_REPOSITORY="/tmp/repo$n"
  log="/tmp/log$n"
  rm -rf /backups /fake /tmp/offsite-ok
  mkdir -p /backups/daily /fake; : > "$log"
}

dump() { echo "$2" > "/backups/daily/$1.sql.gz"; touch -d "@$(($(date +%s) - $3 * 3600))" "/backups/daily/$1.sql.gz"; }

# Runs the script until its first loop is over (it logs a result), then stops it
run() {
  PATH="/fake:$PATH" sh /deployment/offsite-backup.sh > "$log" 2>&1 &
  pid=$!
  i=0
  while [ $i -lt 200 ] && ! grep -qE 'backup finished|FAILED' "$log"; do sleep 0.1; i=$((i + 1)); done
  kill "$pid"
  wait "$pid" 2>/dev/null
}

healthy() { [ -f /tmp/offsite-ok ]; }
logged() { grep -q "$1" "$log"; }
snapshots() { restic snapshots --no-lock --json | grep -o '"short_id"' | wc -l; }

scenario; dump fresh one 1; run
healthy && logged 'initialising' && [ "$(snapshots)" -eq 1 ]
ok "a fresh dump is uploaded to a new repository" $?

run
healthy && ! logged 'initialising' && [ "$(snapshots)" -eq 1 ]
ok "unchanged dumps add no second snapshot" $?

scenario; run
! healthy && logged 'FAILED: no database dump'
ok "no dump fails the run" $?

scenario; dump old one 72; run
! healthy && logged 'over 48 hours old' && [ "$(snapshots)" -eq 1 ]
ok "an old dump is uploaded but fails the run" $?

scenario; dump fresh one 1; restic init -q
for days in 0 0 1 5 12 20 33 60 61 62; do
  echo "$days $((i = i + 1))" > /backups/daily/changed.sql.gz
  restic backup -q /backups --host menlo --tag db --time "$(date -d "@$(($(date +%s) - days * 86400 - 60))" '+%Y-%m-%d %H:%M:%S')"
done
dump fresh two 1; run
# The run's own snapshot, the seven under 35 days, and at least one of the three older ones
kept=$(snapshots)
healthy && [ "$kept" -ge 9 ] && [ "$kept" -le 10 ]
ok "everything from the last 35 days is kept, and older ones are thinned (kept $kept of 11)" $?

scenario; dump fresh one 1; restic init -q; restic backup -q /backups --host menlo --tag db
# Killed while it holds the exclusive lock, as when a deploy replaces the container
restic check --read-data --limit-download 1 >/dev/null 2>&1 &
pid=$!
i=0
while [ $i -lt 100 ] && [ -z "$(ls "$RESTIC_REPOSITORY/locks")" ]; do sleep 0.02; i=$((i + 1)); done
kill -9 "$pid"; wait "$pid" 2>/dev/null
[ -n "$(ls "$RESTIC_REPOSITORY/locks")" ]; log=/dev/null; ok "setup: a lock is left behind" $?
log="/tmp/log$n"; dump second two 1; run
healthy && [ "$(snapshots)" -eq 2 ] && [ -z "$(ls "$RESTIC_REPOSITORY/locks")" ]
ok "a leftover lock is cleared and the backup runs" $?

scenario; dump fresh one 1
# As with a locked bucket, this forget keeps retrying: nothing listens at its S3 address
cat > /fake/restic <<F
#!/bin/sh
if [ "\$1" = forget ]; then
  export AWS_ACCESS_KEY_ID=x AWS_SECRET_ACCESS_KEY=x RESTIC_REPOSITORY=s3:http://127.0.0.1:1/bucket
fi
exec $real_restic "\$@"
F
chmod +x /fake/restic; run
healthy && logged 'retrying after' && logged 'WARNING: restic forget' && logged 'backup finished'
ok "a cleanup that keeps retrying is stopped and only warns" $?

scenario; dump fresh one 1; restic init -q; RESTIC_PASSWORD=wrong run
! healthy && logged 'FAILED: opening' && ! logged 'initialising'
ok "a wrong password fails the run without a new repository" $?

echo "$passes passed, $failures failed"
[ "$failures" -eq 0 ]
