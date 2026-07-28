# Staging compliance setup

This runbook publishes non-production legal drafts and activates consent
recording without authorizing irreversible retention actions. Staging remains a
synthetic-data environment throughout this procedure.

## Safety boundary

- Never enter real traveler or driver information.
- Never upload real identity, licence, insurance, registration, agreement, or
  vehicle files.
- Use only the payment provider's documented test environment and test
  credentials.
- Keep driver-document retention disabled with a zero month value and dry-run
  enabled.
- Do not treat the staging drafts or receipt identity as production-approved
  wording.

## Version and receipt configuration

Set these values in `/srv/etiki/.env` before deploying:

```dotenv
COMPLIANCE_TERMS_POLICY_VERSION='staging-terms-draft-2026-07-28'
COMPLIANCE_PRIVACY_POLICY_VERSION='staging-privacy-draft-2026-07-28'

KYC_DOCUMENT_RETENTION_MONTHS=0
KYC_RETENTION_DRY_RUN=true

RECEIPT_SELLER_LEGAL_NAME='ETIKI STAGING TEST MERCHANT'
RECEIPT_SELLER_TAX_ID='NOT-A-REAL-TAX-ID'
RECEIPT_SELLER_LEGAL_ADDRESS='STAGING ONLY — NOT A LEGAL ADDRESS'
```

The policy identifiers must exactly match the versions printed in the
corresponding staging drafts. The receipt values deliberately cannot be
mistaken for an approved seller identity.

Require the environment file to remain private:

```bash
chmod 600 /srv/etiki/.env
```

## Deploy the application

A successful push to `main` deploys automatically when the staging GitHub
variables and secrets are present. To recreate the stack manually:

```bash
cd /srv/etiki
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml up -d
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml ps
```

Require the API health check to pass:

```bash
curl -fsS https://staging.example.ge/health/ready
```

Replace `staging.example.ge` with the configured public staging hostname.

## Publish the staging legal pages

Sign in to the staging console as an administrator. Under **Content**, create
three pages with these values:

| Source file | Slug | Locale | Kind | Title |
|---|---|---|---|---|
| `ops/legal-templates/terms-staging-2026-07-28.md` | `terms` | `en` | `Page` | Staging terms of service |
| `ops/legal-templates/privacy-staging-2026-07-28.md` | `privacy` | `en` | `Page` | Staging privacy notice |
| `ops/legal-templates/cancellation-policy-staging-2026-07-28.md` | `cancellation-policy` | `en` | `Page` | Staging cancellation policy |

Paste the complete source file into the Markdown body. Preview, save, and
publish each page. Do not invite testers or submit public forms until all three
pages render successfully:

- `/en/terms`
- `/en/privacy`
- `/en/cancellation-policy`

The cancellation page appends a refund table generated from the API's current
booking configuration.

## Verify consent recording

Using synthetic data:

1. Register one test account and accept the terms/privacy checkbox.
2. Submit one test booking and accept the same checkbox.
3. Confirm that each operation writes one terms row and one privacy row.

Run this read-only query in a private database session:

```sql
SELECT
    "Context",
    "Kind",
    "PolicyVersion",
    count(*) AS records,
    max("AtUtc") AS latest
FROM "ConsentRecords"
WHERE "AtUtc" >= CURRENT_TIMESTAMP - interval '1 day'
GROUP BY "Context", "Kind", "PolicyVersion"
ORDER BY "Context", "Kind";
```

The only versions created by these checks must be:

- `staging-terms-draft-2026-07-28`
- `staging-privacy-draft-2026-07-28`

Historical consent rows are append-only and must not be rewritten.

## Verify the retention safety setting

The recurring `kyc-document-retention` job is registered, but a zero month value
must make it exit without selecting or deleting documents. Trigger it from the
admin-only Hangfire dashboard or wait for its daily schedule, then inspect the
API log:

```bash
cd /srv/etiki
docker compose --env-file .env --env-file .deploy.env \
  -f compose.staging.yml logs --since 26h api |
  grep -F 'KYC document retention'
```

The log must say retention is disabled because no period is configured. Any
deletion count is a failed safety check: stop the API and inspect its effective
configuration before continuing.

The traveler-erasure action may be exercised only against a synthetic traveler
whose bookings are terminal. Follow `ops/ERASURE.md`; provider callback bodies
remain unchanged by design.

## Financial-record behavior

Staging has no automatic financial-record expiry. Payment, refund, payout, and
raw callback records remain available for payment-flow and erasure tests. This
is acceptable only because staging contains synthetic data. A production
retention schedule and expiry process are separate launch prerequisites.

## Acceptance checklist

- The stack is healthy and all expected containers are running.
- Terms, privacy, and cancellation pages return rendered content rather than
  404.
- Every draft displays its staging-only warning and version.
- Registration and booking each create two consent records with the expected
  versions.
- Receipt emails display an unmistakable staging test merchant.
- KYC retention logs that it is disabled and deletes nothing.
- No real personal information or live payment credential was used.
- The public staging hostname remains blocked from search indexing.
