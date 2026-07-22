# Traveler erasure runbook

Use the admin console's **Privacy** action only after the requester's identity
has been verified through the approved support process. The action is
irreversible. It anonymizes service PII while preserving booking, consent, and
financial evidence.

## Preconditions

1. Record the verified request in the restricted operations case system. Do not
   copy identity evidence into application notes or repository files.
2. Open a private `psql` session so the email is not written to shell history:

```text
psql "$DATABASE_URL"
\prompt 'Verified traveler email: ' subject_email
```

3. List the matching bookings and record their ids, public codes, statuses, and
   the financial row counts in the restricted case. Do not copy contact fields.

```sql
SELECT "Id", "PublicCode", "Status"
FROM "Bookings"
WHERE upper("ContactEmail") = upper(:'subject_email')
ORDER BY "Id";

SELECT
    count(DISTINCT payment."Id") AS payments,
    count(DISTINCT refund."Id") AS refunds,
    count(DISTINCT item."Id") AS payout_items,
    count(DISTINCT event."Id") AS payment_events
FROM "Bookings" booking
LEFT JOIN "Payments" payment ON payment."BookingId" = booking."Id"
LEFT JOIN "Refunds" refund ON refund."PaymentId" = payment."Id"
LEFT JOIN "PayoutItems" item ON item."BookingId" = booking."Id"
LEFT JOIN "PaymentEvents" event ON event."PaymentId" = payment."Id"
WHERE upper(booking."ContactEmail") = upper(:'subject_email');
```

Every matching booking must be terminal: `Declined`, `Expired`, `Abandoned`,
`CancelledByTraveler`, `CancelledByDriver`, or `Completed`. The API rejects the
action if any matching booking is still active. Resolve an active booking
through the normal booking lifecycle; never change status directly in SQL.

Administrator and driver accounts are also rejected. Drivers use the dedicated
offboarding process because their documents, dispatch access, and operational
history have a separate lifecycle.

## Execute

1. Sign in as an administrator and open **Privacy**.
2. Enter the verified email exactly, review the confirmation, and choose
   **Erase traveler data**.
3. Record the returned erasure audit id and affected-record counts in the
   restricted case. A success response means the database transaction committed.
   On an error, do not assume partial success; inspect application logs using the
   correlation id and retry only after resolving the reported condition.

## Verify

Keep the same private `psql` session open. The following query must return zero
for every row. It checks both structured subject columns and durable JSON logs.

```sql
SELECT source, matches
FROM (
    SELECT 'accounts' AS source, count(*) AS matches
    FROM "AspNetUsers"
    WHERE upper("Email") = upper(:'subject_email')
       OR upper("UserName") = upper(:'subject_email')
    UNION ALL
    SELECT 'bookings', count(*) FROM "Bookings"
    WHERE upper("ContactEmail") = upper(:'subject_email')
    UNION ALL
    SELECT 'booking consent', count(*) FROM "ConsentRecords"
    WHERE upper("SubjectEmail") = upper(:'subject_email')
    UNION ALL
    SELECT 'custom trip requests', count(*) FROM "CustomTripRequests"
    WHERE upper("Email") = upper(:'subject_email')
    UNION ALL
    SELECT 'email log recipients', count(*) FROM "EmailLogs"
    WHERE upper("To") = upper(:'subject_email')
    UNION ALL
    SELECT 'audit JSON', count(*) FROM "AuditLog"
    WHERE strpos(upper("DiffJson"::text), upper(:'subject_email')) > 0
    UNION ALL
    SELECT 'outbox JSON', count(*) FROM "OutboxMessages"
    WHERE strpos(upper("PayloadJson"::text), upper(:'subject_email')) > 0
) checks
ORDER BY source;
```

Enter the comma-separated booking ids captured before execution. The result
must show all target rows present, all erasure timestamps set, all listed PII
fields cleared or replaced, review prose empty, and transition notes absent.

```text
\prompt 'Comma-separated booking ids: ' booking_ids
```

```sql
WITH target AS (
    SELECT unnest(string_to_array(:'booking_ids', ',')::bigint[]) AS id
)
SELECT
    count(*) AS bookings,
    bool_and(booking."PersonalDataErasedAtUtc" IS NOT NULL) AS marked,
    bool_and(booking."ContactEmail" LIKE 'erased-booking-%@example.invalid') AS email_replaced,
    bool_and(booking."ContactName" = 'Erased'
        AND booking."ContactPhone" = 'Erased'
        AND booking."PickupText" = 'Erased'
        AND booking."DropoffText" IS NULL
        AND booking."FlightNumber" IS NULL
        AND booking."Notes" IS NULL
        AND booking."AdminNotes" IS NULL) AS pii_cleared
FROM "Bookings" booking
JOIN target ON target.id = booking."Id";

WITH target AS (
    SELECT unnest(string_to_array(:'booking_ids', ',')::bigint[]) AS id
)
SELECT
    count(*) FILTER (WHERE review."Text" <> '') AS reviews_with_text,
    count(*) FILTER (WHERE transition."Note" IS NOT NULL) AS transitions_with_notes
FROM target
LEFT JOIN "Reviews" review ON review."BookingId" = target.id
LEFT JOIN "BookingStateTransitions" transition ON transition."BookingId" = target.id;
```

Outbox payloads must remain identifier-only. This query must return no rows.
Its allowlist covers every current identifier payload and the non-PII alert kind.
Any new key requires code review before it can be added here.

```sql
SELECT message."Id", message."Type", item.key, item.value
FROM "OutboxMessages" message
CROSS JOIN LATERAL jsonb_each(message."PayloadJson") item
WHERE item.key NOT IN (
        'applicationId', 'bookingId', 'captureMessageId', 'offerId',
        'paymentEventId', 'paymentId', 'refundId', 'requestId', 'kind'
    )
   OR (item.key <> 'kind' AND jsonb_typeof(item.value) <> 'number')
   OR (item.key = 'kind' AND jsonb_typeof(item.value) <> 'string');
```

Compare the retained payment, refund, and payout counts with the preflight
record. They must be unchanged. `PaymentEvents`, including `RawPayloadJson`, are
intentionally retained unchanged as financial evidence. Do not display or edit
raw payloads during verification: a provider callback can contain PII.

`TODO(lasha)`: record the legally approved financial retention period and add
the separate expiry process before production data reaches that age. Traveler
erasure must not be used to shorten that period.

## Backups and recovery

Existing database dumps may contain the pre-erasure values until the fixed
30-day dump lifecycle expires. They are not rewritten in place. Keep the
restricted case and erasure audit id through that window.

If a dump created before this action is restored, keep the restored environment
isolated and side effects disabled. Reapply every verified erasure recorded
after the dump timestamp, rerun this verification, and only then consider
exposing the recovered environment.
