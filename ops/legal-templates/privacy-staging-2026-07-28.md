> **STAGING TEST DOCUMENT — NOT VALID FOR PRODUCTION**
>
> This notice describes test-data processing in the ETIKI staging environment.
> It is not the production privacy notice. Do not enter real personal data,
> upload real documents, or use live payment credentials.

**Document version:** `staging-privacy-draft-2026-07-28`

**Effective in staging:** 28 July 2026

## 1. Staging operator

ETIKI's staging operator controls this test environment. Authorized testers
receive the applicable support and privacy-request channel directly from the
operator.

The production service will identify its registered controller, contact
details, legal bases, transfer safeguards, and approved retention periods in a
separate notice before launch.

## 2. Data processed during tests

Depending on the flow exercised, staging may process:

- account name, email address, password hash, verification state, roles, and
  session records;
- booking contact details, pickup and drop-off text, travel details, notes, and
  price snapshots;
- custom-trip and driver-application form contents;
- test driver profiles, availability, vehicles, vetting status, and uploaded
  document metadata and files;
- payment, refund, payout, settlement, and exact payment-callback test records;
- review ratings, review text, and moderation decisions;
- transactional email recipients and delivery outcomes;
- Telegram test identifiers and message-delivery information;
- IP-derived abuse-control information, request diagnostics, security events,
  and error reports; and
- page views and booking-funnel events when the self-hosted analytics service is
  enabled.

Free-text fields can contain whatever a tester enters. Keep them synthetic.

## 3. Why staging processes this data

Staging uses test data to:

- verify account registration, authentication, authorization, and recovery;
- quote, submit, pay, dispatch, confirm, manage, complete, and review test
  bookings;
- test driver vetting and document-access controls;
- send transactional test messages and operational alerts;
- reconcile sandbox payments, refunds, and payouts;
- prevent abuse, investigate faults, and verify security controls;
- measure whether the test user journey works; and
- prove backup, restoration, anonymization, and retention behavior.

## 4. Configured service providers

Test data may be processed by the services enabled for this staging deployment,
including:

- Cloudflare for edge security, TLS termination support, and Turnstile;
- the hosting provider running the application and database;
- Flitt's test environment for hosted checkout and payment callbacks;
- Brevo for transactional test email when enabled;
- Telegram for driver-dispatch and operations test messages;
- Sentry for error reporting when enabled;
- the self-hosted Umami installation for cookieless analytics when enabled; and
- the independent backup-storage provider when the backup profile is enabled.

Do not assume that a staging integration is confined to one country. Synthetic
data avoids exposing a real person while transfer arrangements are finalized
for production.

## 5. Cookies and browser storage

The authenticated console uses security-related session mechanisms. Turnstile
may use browser signals to verify protected forms. The public site's self-hosted
analytics configuration is designed not to set analytics cookies. Staging does
not use browser storage as permission to submit real information.

## 6. Staging retention and cleanup

Staging retention is operational rather than a production legal schedule:

- processed transactional-outbox rows are automatically removed after
  30 days;
- database backup archives use the configured staging backup period, normally
  30 days;
- traveler test data can be anonymized through the administrator privacy
  action once matching bookings are terminal;
- payment callback bodies remain financial test evidence and are not changed by
  traveler anonymization;
- automatic driver-document deletion remains disabled while the retention
  month value is `0`; and
- remaining test data is removed or replaced during controlled staging cleanup
  and environment resets.

The operator must keep driver-document retention in dry-run mode until a
production retention schedule is formally approved. Staging testers should not
rely on an automatic deletion date and must not upload real documents.

## 7. Backups and deletion

Database backups can contain an earlier version of a record until the configured
backup period expires. Driver-document deletion, when deliberately tested with
synthetic files, uses exact deletion instructions so the independent document
copy can be purged without propagating unrelated storage deletions.

Restored environments remain isolated until post-backup anonymization actions
are reapplied.

## 8. Access and security

Access to administrative pages, private documents, background-job controls, and
operational data is role-restricted. Private documents are retrieved through
short-lived links. Administrative changes are audited with sensitive fields
masked or excluded.

No security measure makes it acceptable to place real identity documents,
payment credentials, or confidential personal information in staging.

## 9. Test-data requests

An authorized tester may ask the staging operator to identify, correct, or
remove their synthetic test records. The operator may instead reset the
relevant fixture or environment. Financial and security evidence may be kept
until the associated test and investigation are complete.

## 10. Changes

The operator may replace this draft when staging behavior or integrations
change. A replacement uses a new policy-version identifier. Existing staging
consent records keep the version that was active when the test form was
submitted.
