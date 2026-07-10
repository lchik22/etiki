#!/usr/bin/env bash
# Restrict Docker-published web ports (80/443) to Cloudflare's edge ranges.
#
# Docker-published ports bypass ufw (packets take the FORWARD path); the
# DOCKER-USER chain is Docker's supported hook for operator rules. This script
# (re)builds an allowlist chain from Cloudflare's published IPv4 ranges and
# points DOCKER-USER at it for traffic addressed to the compose network.
# Idempotent — safe to re-run from cron to pick up range changes.
#
# See README.md in this directory for scope and caveats (IPv6, reboots).

set -euo pipefail

# Must match the subnet pinned in compose.staging.yml.
COMPOSE_SUBNET="${COMPOSE_SUBNET:-172.28.0.0/24}"
CHAIN="CLOUDFLARE-ONLY"

ranges_v4="$(curl -fsS https://www.cloudflare.com/ips-v4)"
if [ -z "$ranges_v4" ]; then
    echo "error: got an empty range list from Cloudflare; keeping existing rules" >&2
    exit 1
fi

iptables -N "$CHAIN" 2>/dev/null || true
iptables -F "$CHAIN"
for range in $ranges_v4; do
    iptables -A "$CHAIN" -s "$range" -j RETURN
done
iptables -A "$CHAIN" -j DROP

# Send only inbound traffic for the published web ports through the allowlist.
# Destination is the compose network because DOCKER-USER sees packets after
# DNAT; container-originated outbound traffic never matches.
rule=(-d "$COMPOSE_SUBNET" -p tcp -m multiport --dports 80,443 -j "$CHAIN")
if ! iptables -C DOCKER-USER "${rule[@]}" 2>/dev/null; then
    iptables -I DOCKER-USER "${rule[@]}"
fi

count="$(echo "$ranges_v4" | wc -l | tr -d ' ')"
echo "ports 80/443 on $COMPOSE_SUBNET restricted to $count Cloudflare IPv4 ranges"
