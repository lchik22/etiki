# ETIKI — Georgia Tourist–Driver Platform

A website connecting tourists to vetted local drivers in Georgia: fixed prices, curated
bookable routes departing Tbilisi, request-to-book with fast driver confirmation via
Telegram, and online payment in GEL.

## Toolchain (pinned)

| Tool | Version | Pinned via |
|---|---|---|
| .NET SDK | 10.0.302 (LTS) | `global.json` |
| Node | 24.18.0 (LTS "Krypton") | `.nvmrc` |
| Angular | 22.x | `src/Web/package.json` + committed lockfile |
| PostgreSQL | 16 | `ops/compose.dev.yml` |

CI builds only with the pinned versions; version bumps are deliberate, reviewed changes.

## Repository layout

```
src/Api/          ASP.NET Core backend (modular monolith) + Dockerfile
src/Web/          Angular workspace: web (SSR public) + console (CSR admin/driver)
src/Web/docker/   container builds for the two frontend apps
tests/Api.Tests/  xUnit + FluentAssertions
ops/              compose, proxy, firewall, backup, and env tooling
data/seeds/       CSV seed data (catalog) — loaded by the importer
```

## Getting started (local dev)

Prereqs: Docker, .NET SDK 10 (respects `global.json`), Node 24 (`nvm use`), and a
Six Labors license key: ImageSharp (image processing) validates one at compile
time. Free for orgs under 1M USD annual gross revenue — request it at
<https://sixlabors.com/pricing/>, then save it as `src/Api/sixlabors.lic`
(git-ignored; never commit it).

```bash
cp .env.example .env                          # fill in as needed; dev defaults work
docker compose -f ops/compose.dev.yml up -d   # local infra (postgres, minio, umami)
dotnet build && dotnet test                    # backend build + tests
dotnet run --project src/Api                   # API on http://localhost:5080
                                               # (5000 is taken by macOS AirPlay Receiver)
```

Integration tests start a disposable Postgres via Testcontainers, so Docker must be
running. If Docker Desktop does not expose the default `/var/run/docker.sock`,
point Testcontainers at it once:

```bash
cat > ~/.testcontainers.properties <<EOF
docker.host=unix://$HOME/.docker/run/docker.sock
docker.socket.override=/var/run/docker.sock
EOF
```

Health checks: `GET /health/live` (process up) · `GET /health/ready` (DB reachable).

### Environment variable conventions

The top sections of `.env.example` are application-native names for running a
process directly during local development. ASP.NET represents nested keys with
double underscores, so `Turnstile__SecretKey` means configuration section
`Turnstile`, property `SecretKey`.

The staging section is the operator interface consumed by Docker Compose. It
uses uppercase snake case such as `TURNSTILE_SECRET_KEY`; Compose maps that
value to the framework-native name inside the relevant container. Similar
values can therefore appear once per execution mode, but a VM operator fills
the staging name rather than the direct-process name. Public browser values are
baked into the web image by the deploy workflow and are kept as GitHub
repository variables; private runtime credentials stay in the VM `.env`.

## Authentication

ASP.NET Identity with roles `Traveler`, `Driver`, `Admin` (seeded at startup; the
admin account comes from `Admin__Email`/`Admin__Password`). Endpoints under
`/api/v1/auth`: `register`, `verify-email`, `resend-verification`, `login`,
`refresh`, `logout`, `me`. Login requires a verified email address and returns a
15-minute access JWT (kept in client memory); session continuity comes from a
30-day rotating refresh token in an httpOnly `Secure` cookie scoped to
`/api/v1/auth`. Reusing an already-rotated refresh token revokes the whole token
family. Transactional email goes through Brevo (`Email__BrevoApiKey`); without an
API key, emails are written to the application log so verification links remain
usable in dev. Anonymous login, registration, and verification-email resend each
require a console-host Turnstile token with their own action; refresh, logout, and
email-link verification rely on their existing narrow credentials instead.
Authentication requests are limited to 5 per resolved client IP per minute.
Booking submit is limited to 3, and each public lead form to 5; a rejected window
returns HTTP 429 with `Retry-After`. Booking received, confirmation, decline/expiry, cancellation,
driver-update, trip-reminder, and captured-payment receipt emails are delivered
from the transactional outbox. Receipt amounts come from the immutable booking
price snapshot and are always denominated in GEL. The seller identity printed
on a receipt is configured with `Receipt__SellerLegalName`,
`Receipt__SellerTaxId`, and `Receipt__SellerLegalAddress`; their checked-in
`TODO(lasha)` values must be replaced after accountant review and before real
payments are accepted. Each outbox email carries a stable provider idempotency
key; every attempt is recorded in `EmailLogs`, with at most one successful log
per key.

Driver dispatch cards are delivered through the transactional outbox using the
Telegram bot configured by `Telegram__BotToken`. Operational booking alerts go
to the numeric group/channel configured by `Telegram__OpsChatId`; the bot must
belong to that chat and have permission to post. Normal dispatch retries stop
once the provider message id is persisted. Repeated failures mark the offer for
operations follow-up and enqueue a durable channel alert while automatic retries
continue.

Booking time windows run as Hangfire recurring sweeps backed by the existing
PostgreSQL database (Hangfire owns its separate `hangfire` schema). Dispatch
reminders, overdue-confirmation escalation, and confirmation expiry scan every
minute; confirmed-trip reminders scan every 15 minutes; trip auto-completion
runs hourly; processed outbox retention runs daily. The default confirmation
windows are 20/40/60 minutes and processed outbox rows are retained for 30 days.
The Hangfire dashboard is available at `/hangfire` to authenticated admins;
anonymous callers receive 401 and authenticated non-admins receive 403.

Driver offboarding is an explicit terminal status. An active driver must first
be suspended; offboarding then unlinks their account, revokes the Driver role,
disconnects Telegram, and starts the private-document retention clock. The
daily `kyc-document-retention` Hangfire job is disabled while
`Compliance__KycDocumentRetentionMonths` is `0`. After the legally approved
month count is configured, leave `Compliance__KycRetentionDryRun=true` and
verify the candidate count in structured logs before switching it to `false`.
Real runs permanently purge all MinIO versions, remove document rows, and queue
exact off-VM deletions for the next backup run; ordinary object deletions still
do not propagate to backups. Staging maps these settings from
`KYC_DOCUMENT_RETENTION_MONTHS` and `KYC_RETENTION_DRY_RUN`.

Administrators fulfill verified traveler erasure requests from the console's
**Privacy** page. The action refuses active bookings and protected staff/driver
accounts, anonymizes traveler PII and durable delivery/audit traces, disables
guest links and account login, and preserves financial records. Follow
`ops/ERASURE.md` for preflight, outbox verification, retained provider-event
handling, and recovery precautions.

Traveler cancellation quotes use the configured booking matrix: full refund at
least 48 hours before pickup, 50% from 24 to 48 hours, and zero below 24 hours;
requests cancelled before driver confirmation are always quoted at 100%. The
thresholds and partial percentage are configured through the
`Booking__Cancellation*` variables in `.env.example`.

Authenticated drivers issue a one-time Telegram link at
`POST /api/v1/driver/telegram-link`; the bot consumes it from a private-chat
`/start` update. Telegram posts updates to `POST /api/v1/telegram/webhook` with
the configured `Telegram__WebhookSecret` header value. Configure the same
secret when registering the webhook with Telegram.

Frontend (Angular workspace in `src/Web`: `web` = public site with SSR, `console` = admin/driver app):

```bash
cd src/Web && npm install
npm run dev:web      # public app (SSR dev) on http://localhost:4200
npm run dev:console  # console app on http://localhost:4200
npm test             # unit tests for both apps (vitest, single run)
```

The console signs in against the API: its dev server proxies `/api` to
`http://localhost:5080` (`src/Web/proxy.conf.json`), so run the API alongside
it and sign in with the seeded admin account. In deployment the API is served
same-origin under `/api`, so no proxy or CORS is involved there.

## Booking and driver-loop dry run

Before testing, configure `TELEGRAM_BOT_TOKEN`, `TELEGRAM_BOT_USERNAME`,
`TELEGRAM_WEBHOOK_SECRET`, `TELEGRAM_OPS_CHAT_ID` and the Brevo sender, and
import a published route with a price. Without the bot username the console
cannot issue a Telegram deep link. Use test contact details only.

Each driver needs a console account and a Telegram chat of their own. **A
private Telegram chat authorizes exactly one driver**, so two drivers mean two
Telegram accounts on two phone numbers — one account cannot answer for both.
For each driver:

1. The driver opens the console, chooses **Create an account**, registers, and
   opens the verification link from their email; the link lands on the console
   and sign-in requires a confirmed address.
2. In **Drivers → the driver → Console account**, link that email and their
   contact phone. This grants console access and supplies the phone shown to
   travelers on confirmed bookings, so a confirmed booking cannot email the
   traveler until it is set.
3. Add a vehicle whose class matches the route price, upload the profile photo,
   approve the six documents, mark the interview and price-matrix checks, then
   move the driver **Applied → Vetting → Active**.
4. The driver signs in to the console, opens **Telegram**, and follows the
   deep link from their own Telegram account to bind their chat.

Synthetic catalog records for this run live in `data/staging-fixtures/`
(`dotnet run --project src/Api -- import data/staging-fixtures`).

Then run the loop:

1. Open `/en/book` on the public site, choose a pickup at least 24 hours away,
   request a fixed-price quote, complete Turnstile, and submit. Record the
   `GT-…` reference and confirm the booking-received email arrives.
2. Confirm that each eligible driver's Telegram card shows the route, date,
   pickup, passengers, vehicle class, and actions. Tap **Confirm** on one card;
   a second driver's late action must say the request is already taken.
3. Open **Bookings** in the admin console. The detail page must show the
   creation and confirmation transitions with actors, one confirmed offer, and
   every losing offer as superseded. Confirm that the traveler received the
   driver name, vehicle, plate, and phone, and that the trip appears in the
   winning driver's console.
4. With the incoming driver's consent obtained by phone, use **Force reassign**.
   Verify the self-transition, outgoing superseded offer, incoming confirmed
   offer, and updated-driver email.
5. Create a manual booking from **Bookings → Create manual booking**. It must be
   marked manual/offline, show money collected by the driver, and reach the
   chosen driver through the same Telegram flow.

To prove expiry safely on staging, temporarily set the three VM values below,
recreate only the API container, submit a booking without answering it, and
verify the operations escalation followed by `Expired` status and expired open
offers. Restore `20/40/60` immediately after the check.

```dotenv
BOOKING_DISPATCH_REMINDER_MINUTES=1
BOOKING_CONFIRMATION_ESCALATION_MINUTES=2
BOOKING_CONFIRMATION_EXPIRY_MINUTES=3
BOOKING_PAYMENT_ABANDON_MINUTES=60
```

To prove outbox recovery, temporarily replace `TELEGRAM_BOT_TOKEN` on staging
with an invalid value and recreate only the API container. Submit a test
booking, wait until the booking detail shows a send failure, restore the real
token, and recreate the API container again. The existing outbox row must
deliver the card automatically; verify only one Telegram card has a persisted
message id. Never print the real token or leave the invalid value in place.

For both configuration checks, recreate the API with:

```bash
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml up -d api
```

To exercise the real SSR server (server-rendered HTML, /sitemap.xml proxied
from the API, /robots.txt generated per request so its Sitemap line carries the
serving host):

```bash
cd src/Web && npm run build && npm run serve:ssr:web   # http://localhost:4000
curl -s http://localhost:4000/en | grep "Private drivers"  # proves server rendering
```

The SSR server reads `API_BASE_URL` (sitemap proxy target, and the origin the
render process calls for catalog data so route pages arrive fully server-rendered)
and `NG_ALLOWED_HOSTS` (Host-header allowlist; defaults to `localhost`, deployment
sets the site host).

### Payment gateway

Payment operations are isolated behind `IPaymentGateway`. Local development and
automated tests default to the deterministic `fake` provider; its successful
path authorizes first and requires a separate capture, matching the production
preauthorization workflow. Set `Payments__Fake__Outcome=failure` to exercise a
checkout decline without contacting an external service. Public web submissions
now create a `PendingPayment` booking and one payment row, then return a checkout
URL without dispatching a driver. Visiting the fake checkout durably enqueues the
same callback-resolution path used in production.

The `flitt` provider creates GEL card-only hosted checkouts with a 55-minute
lifetime and holds funds for later capture. It sends only the payment identifier,
amount, fixed order description, and return/callback URLs—never traveler data.
`POST /api/v1/payments/callback` atomically stores the exact callback body and
an identifier-only outbox message before acknowledging it. The outbox handler
checks the callback signature, performs an authoritative Flitt order-status
request, reconciles provider reference, GEL amount, and currency, then applies
only a legal forward payment transition. Forged callbacks remain audit records
without changing money state; redeliveries and replays are state-machine no-ops.
An authorized callback opens the confirmation window and dispatches drivers;
driver confirmation queues capture. Unpaid bookings are abandoned after 60
minutes. A paid callback that loses the abandonment race leaves the booking
closed, queues a full reversal, and alerts ops. Capture and reversal requests
use the same signed server-to-server client; each reversal first creates a
local refund and uses that refund identifier as its stable retry key.

Select Flitt with `Payments__Provider=flitt` and set
`Payments__Flitt__MerchantId` plus `Payments__Flitt__PaymentSecret`. Startup
fails closed if either credential is missing. Staging maps these settings from
`FLITT_MERCHANT_ID` and `FLITT_PAYMENT_SECRET` in its deployment environment;
use only Flitt's shared test merchant there.

### Display currencies

Catalog, booking, and manage-booking prices can be displayed in GEL, USD, or
EUR. The API imports the latest official USD/EUR rates from the National Bank
of Georgia once per day and stores each publication by its effective date.
These conversions are indicative presentation values only: quotes, Flitt
orders, receipts, refunds, and settlement always use the integer GEL amount.
If the rate feed is unavailable, GEL pricing and checkout continue normally.

The feed defaults to the official NBG JSON endpoint. Override it locally with
`Nbg__RatesUrl` or on staging with `NBG_RATES_URL`. The Hangfire job id is
`nbg-fx-rate-import`; rerunning it for the same publication updates the existing
USD/EUR pair without creating duplicates.

### Public media

Driver, place, and vehicle photos live in the world-readable `media` bucket and are
referenced by object key. The public site serves them from its own origin at
`/media/<key>`: Caddy proxies that path to the object store (read-only — anything
other than `GET`/`HEAD` gets a 405), and `ng serve` proxies it locally via
`proxy.conf.json`. Pages therefore use root-relative URLs and need no media origin
configured. Nothing private may be written to `media`; private files belong in the
`docs` bucket, which is reachable only through short-lived signed URLs.
Multipart bodies are bounded before ASP.NET buffers them. Image and document
uploads are size-capped, extension/magic-byte checked, and revalidated by decoding
raster images or checking the PDF end marker; the server derives stored content
types instead of trusting the multipart header. Catalog imports accept only the
six named UTF-8 `.csv` files, at most 2 MiB each and 12 MiB in aggregate.

```bash
curl -sI http://localhost:4200/media/<key> | head -1   # 200 via the dev proxy
```

### Public lead forms

`/en/custom-trip` and `/en/drive-with-us` record a `CustomTripRequest` or a
`DriverApplication` and raise an ops alert in the same transaction; both are
worked from the ops Telegram channel, so the alert carries the submitter's
contact details. With no `TELEGRAM_OPS_CHAT_ID` configured the alert only reaches
the application log, and the record is still written.

Each public form declares its own Turnstile action (`booking_submit`,
`custom_trip_submit`, `driver_application_submit`) and the API verifies the token
against the action its own endpoint expects, so a token solved on one form is
rejected by another. Local development uses an in-process verifier that accepts
any non-empty token; both Angular apps use Cloudflare's always-passing test site key.

```bash
curl -s -X POST http://localhost:5080/api/v1/driver-applications \
  -H 'content-type: application/json' \
  -d '{"name":"Test","email":"t@example.test","phone":"+995500000000","city":"Tbilisi",
       "vehicleDesc":"Sedan, 4 seats","languages":"English","turnstileToken":"dev"}' -i | head -1
```

### Content pages

Guides and static pages (legal text, the insurance rules) are authored in the
console under **Content**, in markdown, and published from there — correcting a
live page is an edit, not a deploy. Each row is one page in one language; the
same slug is republished per locale.

The API stores markdown and serves rendered HTML, so no markdown code ships to
the browser. The renderer is also the sanitizer: raw HTML in a page body is
escaped to visible text, and link targets are limited to `http`, `https`,
`mailto`, or no scheme at all — a `javascript:` or `data:` target is dropped and
the author's text kept. The editor's preview calls the same rendering endpoint
the public page uses, so it cannot show something the published page would not.

A draft answers 404 publicly, exactly as an unknown slug does, so an unpublished
page cannot be found by guessing its URL.

Published content appears on the public site immediately: guides at
`/en/guides/<slug>` with a guide index at `/en/guides`, and editorial pages at
`/en/<slug>`. The bare-slug route is matched last so it cannot shadow a real
route, and each page answers on exactly one URL — a guide requested at
`/en/<slug>`, or a page at `/en/guides/<slug>`, renders not-found and is marked
`noindex`, so two URLs never compete for the same content.

```bash
curl -s http://localhost:5080/api/v1/content/insurance-2026 | head -c 200  # published page
curl -s http://localhost:5080/api/v1/guides                                # published guides
curl -s http://localhost:4000/en/guides/money-and-atms | grep ld+json      # Article metadata
```

### About, contact, and legal pages

The site footer carries the secondary navigation and the legal links, and
appears on every marketing page. The about page (`/en/about`) is a coded
template with translated copy, so its contact affordances are structured markup
rather than authored links. The WhatsApp button and contact email come from
build-time web configuration (`whatsappNumber`, `contactEmail`); an unset value
renders no link at all rather than a dead one, so a missing number degrades the
page instead of breaking it.

The legal pages are authored content at reserved slugs — `terms`, `privacy`,
and `cancellation-policy` — reached from the footer. Until they are authored,
those links resolve to the styled not-found page. The cancellation page is the
one exception to pure authoring: its prose is CMS content, but the refund table
below it is generated from the tiers the API publishes at
`/api/v1/bookings/options`, so the page states exactly what the refund
calculator pays and cannot drift from it.

Dated, conspicuously non-production drafts for exercising these pages on
staging live under `ops/legal-templates/`. Follow
`ops/STAGING-COMPLIANCE.md` to publish them with matching consent versions,
synthetic receipt identity, and retention deletion disabled. They are test
fixtures, not production-approved legal text.

Registration and public booking submit each require an unchecked terms-and-
privacy checkbox. A successful submission writes separate, append-only consent
records for the current terms and privacy versions in the same transaction as
the account or booking. Set `Compliance__TermsPolicyVersion` and
`Compliance__PrivacyPolicyVersion` for a directly run API; staging maps the
operator-facing `COMPLIANCE_TERMS_POLICY_VERSION` and
`COMPLIANCE_PRIVACY_POLICY_VERSION` values. Publish the matching CMS page before
changing its version, and never rewrite historical consent rows after a policy
update. Manual bookings do not claim traveler consent because the public form
was not used.

A not-found render answers a real HTTP 404 wherever it happens — an unknown
path, an unknown slug, or a page whose subject could not be resolved — so a
missing page is never served as 200.

## Database migrations

EF Core migrations live in `src/Api/Infrastructure/Migrations`. The API applies the
full chain automatically at startup when `MIGRATE_ON_START=true` (default in dev/staging).

```bash
dotnet ef migrations add <Name> --project src/Api
```

## Catalog data import

Catalog records (places, drive times, routes, stops, prices, add-ons) load from
CSV files via an idempotent importer — records are upserted by slug/code, so
re-running the same files changes nothing. File formats are documented in
`data/seeds/README.md`.

```bash
dotnet run --project src/Api -- import data/seeds [--dry-run]   # CLI (DB must be migrated)
# or: POST /api/v1/admin/catalog/import (multipart form, admin only, ?dryRun=true)
```

## Environment variables

All configuration comes from environment variables — see `.env.example` (kept current;
CI fails if a referenced variable is missing from it). No secrets in the repo, ever.

## CI

Every PR and push to `main` runs `.github/workflows/ci.yml`: backend build
(warnings are errors) + tests, the **full migration chain applied to a fresh
Postgres**, known-vulnerability audits (`dotnet list package --vulnerable`,
`npm audit`), frontend tests + builds with the pinned Node/npm toolchain, and
a check that every env variable referenced by the ops files is documented in
`.env.example`. A red pipeline blocks deploy.

## Staging deployment

A merge to `main` deploys automatically once CI is green: the workflow builds
four images (`etiki-api`, `etiki-web`, `etiki-console`, `etiki-backup`), pushes them to
GHCR tagged with the git SHA (also used as the Sentry release), then over SSH
refreshes the ops files on the VM, runs `docker compose pull && up -d`, and
gracefully reloads Caddy so mounted configuration changes take effect without
waiting for its container definition to change.
The deploy job is skipped until the `STAGING_WEB_HOST` repository variable is
set, so CI stays green before the VM exists.

Topology: **Cloudflare** (proxied DNS, Full strict) → **Caddy** (Cloudflare
Origin CA certificate, security-header baseline) → containers. The API is
served same-origin under `/api/*` and `/health/*` on each app host — no CORS
anywhere. Public hostnames are env-driven (`WEB_HOST`, `CONSOLE_HOST`,
`UMAMI_HOST`) and must be single-level subdomains of the apex: Cloudflare
Universal SSL and a `*.apex` Origin CA certificate each cover exactly one
label. The real client IP travels as `CF-Connecting-IP` and is honored by the
API only from the front proxy's network (`ForwardedHeaders__TrustedNetworks`);
rate-limit partitions use that resolved address, never forwarding-header text.
The origin firewall accepts web traffic from Cloudflare's ranges only — see
`ops/firewall/README.md`.

### One-time VM bootstrap

1. Install Docker (with the compose plugin) and create `/srv/etiki`.
2. Install `/srv/etiki/.env` owned by the deploy user with mode `600` (for
   example, `install -m 600 /dev/null /srv/etiki/.env`), then fill it from
   `.env.example` — the staging
   section (hosts, `IMAGE_PREFIX`, Sentry DSN, `JWT_SIGNING_KEY`, admin seed
   account, Brevo key, Telegram bot token/username/webhook secret/ops chat id)
   plus real credentials for postgres, MinIO, umami, and the independent off-VM
   backup bucket. Backup credentials and direct Telegram-alert settings are
   documented in `ops/BACKUPS.md`. Every deploy checks the
   file owner and mode before reading it and stops if either is wrong. Create a Turnstile
   widget restricted to both the public and console staging hostnames, set its public site key as
   the `STAGING_TURNSTILE_SITE_KEY` GitHub repository variable, and set its
   private key as `TURNSTILE_SECRET_KEY` in the VM `.env`; protected public writes fail
   closed until both sides are configured. Booking/lead actions must resolve to
   the public hostname, while `auth_login`, `auth_register`, and
   `auth_resend_verification` must resolve to the console hostname. In the
   Umami dashboard (served at `UMAMI_HOST`), add a website for the public site
   and set its id as the `STAGING_UMAMI_WEBSITE_ID` repository variable and the
   analytics host as `STAGING_UMAMI_HOST`; the public site loads no tracker and
   records no funnel events until both are set.
3. Put the Cloudflare Origin CA pair at `/srv/etiki/certs/origin.crt` and
   `/srv/etiki/certs/origin.key` (issue it for the apex + `*` wildcard).
4. Apply the firewall (`ops/firewall/README.md`): 80/443 from Cloudflare
   ranges only, SSH from admin IPs; prefer the provider's firewall.
5. Create a dedicated deploy SSH keypair; the public key goes to
   `~/.ssh/authorized_keys` on the VM, the private key to GitHub secrets.

The public SSR server and Caddy's console policy send
`Content-Security-Policy-Report-Only` by default. Every public HTML response has
a unique script nonce and `Cache-Control: private, no-store, no-transform`, so
Cloudflare must not cache the nonce or inject its RUM beacon; Umami remains the
only browser analytics tracker. Disable Cloudflare Web Analytics/RUM automatic
injection for the zone as well, keeping dashboard configuration aligned with the
origin contract. Exercise the public booking/lead flows, console authentication
and uploads, maps, analytics, and Sentry on staging for a clean week while
checking browser CSP violations. Then set
`CSP_HEADER=Content-Security-Policy` in the VM `.env` and redeploy; no source edit
is needed. The public allowlist lives in `src/Web/projects/web/src/csp.ts`, while
the console allowlist lives in `ops/Caddyfile`. If enforcement uncovers a missed
first-party dependency, correct only the narrow policy that owns that surface,
redeploy, and restart the observation window.

Operate the stack on the VM with:

```bash
cd /srv/etiki
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml <command>
```

`.deploy.env` is written by each deploy and pins `IMAGE_TAG`/`SENTRY_RELEASE`
to the last deployed commit.

The backup container runs nightly outside the application and copies a validated
PostgreSQL dump plus the `docs` and `media` buckets to independent S3-compatible
storage. It retains database dumps for 30 days by default and alerts the
operations Telegram chat directly on success or failure. Provisioning, the
first-run check, and the credential-failure drill are documented in
[`ops/BACKUPS.md`](ops/BACKUPS.md); database validation and recovery are
documented in [`ops/RESTORE.md`](ops/RESTORE.md).

### GitHub configuration

| Kind | Name | Value |
|---|---|---|
| variable | `STAGING_WEB_HOST` | public site host, e.g. `staging.example.ge` — also enables the deploy job |
| variable | `STAGING_TURNSTILE_SITE_KEY` | public site key for the Turnstile widget restricted to both public and console staging hosts |
| variable | `STAGING_WHATSAPP_NUMBER` | contact WhatsApp number, digits only with country code (no `+`); empty hides the button |
| variable | `STAGING_CONTACT_EMAIL` | public contact email; empty hides the email link |
| variable | `STAGING_UMAMI_HOST` | analytics host serving the tracker script, e.g. `analytics.example.ge`; empty ships no tracker |
| variable | `STAGING_UMAMI_WEBSITE_ID` | website id from the Umami dashboard for the public site; empty ships no tracker |
| secret | `STAGING_SSH_HOST` / `STAGING_SSH_USER` | VM address and deploy user |
| secret | `STAGING_SSH_KEY` | private key of the deploy keypair |
| secret | `STAGING_KNOWN_HOSTS` | output of `ssh-keyscan <vm-host>` |
| secret | `WEB_SENTRY_DSN` / `CONSOLE_SENTRY_DSN` | frontend Sentry DSNs (optional; empty disables) |
| secret | `SIXLABORS_LICENSE_KEY` | Six Labors license key — required by the backend build/test job and the API image build |

## Monitoring

- Sentry: backend + both Angular apps, DSN-gated (disabled when unset, so local
  dev needs no account); releases tagged with the git SHA by the deploy pipeline.
- Uptime: UptimeRobot monitor `ETIKI staging /health/live` checks
  `https://staging.etiki.ge/health/live` every 5 minutes, alerting by email —
  this exercises the whole chain (Cloudflare → Caddy → API).
- Backups: the dedicated backup container sends a direct Telegram result for
  every nightly run; absence of the expected success alert is an incident.
- Analytics: self-hosted, cookieless Umami at `UMAMI_HOST`. The public site
  loads the tracker in the browser when `STAGING_UMAMI_HOST`/`STAGING_UMAMI_WEBSITE_ID`
  are set, reporting page views plus the funnel events `view_route`,
  `begin_booking`, and `submit_booking`.
