# Origin firewall — Cloudflare-only ingress

The origin VM must accept web traffic (80/443) **only from Cloudflare's edge
ranges**, plus SSH for administration. Everything else is denied. This makes a
direct-to-origin request — including one carrying a spoofed `CF-Connecting-IP`
or `X-Forwarded-For` header — undeliverable, which is half of the trusted-proxy
chain (the other half: the API honors forwarded headers only from the front
proxy's network).

## Preferred: provider-level firewall

If the VM provider offers a network firewall (Hetzner Cloud Firewall,
DigitalOcean Cloud Firewall, etc.), use it — it filters before packets reach
the VM and is immune to the Docker/iptables interplay described below.

Rules:

| Direction | Port | Source |
|---|---|---|
| in | 22/tcp | your admin IP(s), or provider VPN |
| in | 80/tcp, 443/tcp | Cloudflare ranges: https://www.cloudflare.com/ips-v4 and /ips-v6 |
| in | everything else | deny |

Cloudflare's ranges change rarely but do change — re-check them when
Cloudflare announces updates (they publish at the URLs above).

## Fallback: on-VM script (`cloudflare-docker-firewall.sh`)

Docker publishes container ports through the iptables FORWARD path, which
host firewalls like ufw do **not** filter — a plain `ufw deny 443` has no
effect on a Docker-published port. The supported hook for operator rules is
the `DOCKER-USER` chain, which this script manages:

- builds a `CLOUDFLARE-ONLY` allowlist chain from Cloudflare's published IPv4
  ranges;
- routes traffic destined for the compose network's published web ports
  (80/443) through it; everything not from Cloudflare is dropped.

SSH is a host-level port (not Docker-published), so manage it with ufw as
usual:

```bash
ufw allow OpenSSH
ufw enable
```

Install and schedule:

```bash
sudo ./cloudflare-docker-firewall.sh          # apply now
# refresh ranges weekly (root crontab):
# 0 4 * * 1 /srv/etiki/firewall/cloudflare-docker-firewall.sh
```

Caveats of the fallback (reasons to prefer the provider firewall):

- IPv4 only. Give the origin hostname an A record only (no AAAA) in
  Cloudflare's DNS so the edge connects over IPv4; direct IPv6 connections
  arrive via Docker's userland proxy with a rewritten source address that is
  not in the allowlist, so they are dropped — blocked, but as a side effect.
- `iptables` rules do not survive a reboot by themselves — the cron line above
  (or `iptables-persistent`) must restore them.
- On-VM `curl https://localhost` also arrives with a rewritten source address
  and is dropped; test through Cloudflare or from inside the compose network.
