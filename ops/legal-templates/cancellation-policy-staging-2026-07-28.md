> **STAGING TEST DOCUMENT — NOT VALID FOR PRODUCTION**
>
> This page is used to test cancellation quotes, state transitions, and sandbox
> refund behavior. It does not govern real trips or real payments.

**Document version:** `staging-cancellation-draft-2026-07-28`

**Effective in staging:** 28 July 2026

## How the staging cancellation test works

The refund schedule rendered below is populated from the same staging
configuration used by the booking refund calculator. The booking-management
page calculates and displays the test refund before a traveler confirms
cancellation.

A traveler may cancel through the signed booking-management link only while the
booking is awaiting driver confirmation or is confirmed.

- If the traveler cancels before a driver confirms, the test refund is always
  the full booking total.
- If the traveler cancels after confirmation, the configured time-before-pickup
  tiers shown below apply.
- If a driver or the platform cancels a confirmed booking, the test refund is
  always the full booking total.

Cancellation is irreversible. The resulting refund or reversal is sent through
the configured payment-provider test environment and has no real financial
value. Provider processing and test-message delivery may finish after the
booking status changes.

Use only synthetic bookings and sandbox payment credentials when exercising
this page.
