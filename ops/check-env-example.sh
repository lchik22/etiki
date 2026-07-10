#!/usr/bin/env bash
# Every variable interpolated by the compose files and the Caddyfile must be
# documented in .env.example — a variable referenced by infrastructure but
# missing from the template is how a deploy discovers configuration by failing.
# Run from anywhere; CI runs it on every build.

set -euo pipefail

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
env_example="$repo_root/.env.example"

# ${VAR}, ${VAR:-default}, ${VAR:?message} in compose files; {$VAR} in Caddyfiles.
referenced="$(
    {
        grep -hoE '\$\{[A-Za-z_][A-Za-z0-9_]*(:?[-?][^}]*)?\}' "$repo_root"/ops/compose.*.yml \
            | sed -E 's/^\$\{([A-Za-z_][A-Za-z0-9_]*).*/\1/'
        grep -hoE '\{\$[A-Za-z_][A-Za-z0-9_]*\}' "$repo_root"/ops/Caddyfile \
            | sed -E 's/^\{\$([A-Za-z_][A-Za-z0-9_]*)\}$/\1/'
    } | sort -u
)"

missing=0
while IFS= read -r var; do
    if ! grep -qE "^${var}=" "$env_example"; then
        echo "missing from .env.example: $var" >&2
        missing=1
    fi
done <<< "$referenced"

if [ "$missing" -ne 0 ]; then
    exit 1
fi
echo ".env.example covers all $(echo "$referenced" | wc -l | tr -d ' ') referenced variables"
