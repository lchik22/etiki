# ETIKI — Georgia Tourist–Driver Platform

A website connecting tourists to vetted local drivers in Georgia: fixed prices, curated
bookable routes departing Tbilisi, request-to-book with fast driver confirmation via
Telegram, and online payment in GEL.

## Toolchain (pinned)

| Tool | Version | Pinned via |
|---|---|---|
| .NET SDK | 10.0.301 (LTS) | `global.json` |
| Node | 24.18.0 (LTS "Krypton") | `.nvmrc` |
| Angular | 22.x | `src/Web/package.json` + committed lockfile |
| PostgreSQL | 16 | `ops/compose.dev.yml` |

CI builds only with the pinned versions; version bumps are deliberate, reviewed changes.

## Repository layout

```
src/Api/          ASP.NET Core backend (modular monolith)
src/Web/          Angular workspace: web (SSR public) + console (CSR admin/driver)
tests/Api.Tests/  xUnit + FluentAssertions
ops/              docker compose files, Caddyfile, deploy scripts
data/seeds/       CSV seed data (catalog) — loaded by the importer
```

## Getting started (local dev)

Prereqs: Docker, .NET SDK 10 (respects `global.json`), Node 24 (`nvm use`).

```bash
cp .env.example .env                          # fill in as needed; dev defaults work
docker compose -f ops/compose.dev.yml up -d   # local infra (postgres, minio, umami)
dotnet build && dotnet test                    # backend build + tests
dotnet run --project src/Api                   # API on http://localhost:5080
                                               # (5000 is taken by macOS AirPlay Receiver)
```

Health checks: `GET /health/live` (process up) · `GET /health/ready` (DB reachable).

Frontend:

```bash
cd src/Web && npm run dev:web      # public app (SSR dev)
cd src/Web && npm run dev:console  # console app
```

## Database migrations

EF Core migrations live in `src/Api/Infrastructure/Migrations`. The API applies the
full chain automatically at startup when `MIGRATE_ON_START=true` (default in dev/staging).

```bash
dotnet ef migrations add <Name> --project src/Api
```

## Environment variables

All configuration comes from environment variables — see `.env.example` (kept current;
CI fails if a referenced variable is missing from it). No secrets in the repo, ever.

## Monitoring

- Sentry: backend + both Angular apps, releases tagged with the git SHA.
- Uptime: staging `/health/live` — TODO(lasha): create the UptimeRobot check and
  document it here.
