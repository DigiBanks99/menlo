#!/usr/bin/env bash
# SessionStart hook for Claude Code cloud sessions (see README.md in this folder).
# Starts Docker, trusts the HTTPS dev certificate and exports the .NET and Aspire
# variables for the session. It does nothing on a local machine, and it never
# blocks a session: a step that fails is reported and skipped.
set -uo pipefail

if [ "${CLAUDE_CODE_REMOTE:-}" != "true" ]; then
    exit 0
fi

warn() { echo "session-start: $*" >&2; }

# --- .NET (dotnetup) and Aspire variables ---
# The environment's setup script installs these; ~/.bashrc puts them on PATH,
# but the agent's shells don't read it, so export them for the session.
dotnet_root="/root/.local/share/dotnetup/dotnet"
dotnetup_dir="/root/.dotnetup"
aspire_bin="/root/.aspire/bin"

export DOTNET_ROOT="$dotnet_root"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export ASPIRE_BIN="$aspire_bin"
export PATH="$dotnetup_dir:$dotnet_root:$aspire_bin:$PATH"

# --- HTTPS dev certificate ---
# On Linux, `--trust` adds the certificate to the browser (NSS) store and writes
# it to ~/.aspnet/dev-certs/trust; OpenSSL clients trust it only when that folder
# is in SSL_CERT_DIR.
cert_trust_dir="$HOME/.aspnet/dev-certs/trust"
case ":${SSL_CERT_DIR:-}:" in
    *":$cert_trust_dir:"*) ;;
    *) export SSL_CERT_DIR="$cert_trust_dir:${SSL_CERT_DIR:-/usr/lib/ssl/certs}" ;;
esac
# `--trust` exits non-zero (partial trust) unless SSL_CERT_DIR already lists the folder.
if command -v dotnet >/dev/null 2>&1; then
    if ! dotnet dev-certs https --trust >/dev/null 2>&1; then
        warn "could not fully trust the HTTPS dev certificate; run 'dotnet dev-certs https --trust' to see why"
    fi
else
    warn "dotnet not found at $dotnet_root; skipping dev certificate trust"
fi

if [ -n "${CLAUDE_ENV_FILE:-}" ]; then
    {
        echo "export DOTNET_ROOT=\"$dotnet_root\""
        echo "export DOTNET_CLI_TELEMETRY_OPTOUT=1"
        echo "export ASPIRE_BIN=\"$aspire_bin\""
        echo "export SSL_CERT_DIR=\"$SSL_CERT_DIR\""
        echo "export PATH=\"$dotnetup_dir:$dotnet_root:$aspire_bin:\$PATH\""
    } >>"$CLAUDE_ENV_FILE"
fi

# --- Docker daemon, for Testcontainers ---
# The daemon is started with nohup, not through the init system, so `service docker status`
# says "not running" even when it is. Check with `docker ps`. The line printed to stdout
# at the end of this step is added to the session's context, so the state is never a guess.
if command -v dockerd >/dev/null 2>&1; then
    if ! docker info >/dev/null 2>&1; then
        (nohup dockerd >/tmp/dockerd.log 2>&1 &)
        for _ in $(seq 1 30); do
            docker info >/dev/null 2>&1 && break
            sleep 1
        done
    fi
    if docker info >/dev/null 2>&1; then
        echo "session-start: Docker is running. Database and browser tests use Testcontainers; leave MENLO_TEST_POSTGRES unset."
    else
        warn "Docker did not start; see /tmp/dockerd.log"
        echo "session-start: Docker did NOT start (see /tmp/dockerd.log). Database and browser tests need MENLO_TEST_POSTGRES."
    fi
else
    warn "dockerd not installed; database and browser tests need MENLO_TEST_POSTGRES"
    echo "session-start: dockerd is not installed. Database and browser tests need MENLO_TEST_POSTGRES."
fi

exit 0
