> **STAGING TEST DOCUMENT — NOT VALID FOR PRODUCTION**
>
> This document exists only to test page publication, consent recording, booking
> flows, and payment-provider sandbox behavior. It does not govern real trips,
> real payments, or production users. Use synthetic information and test payment
> credentials only.

**Document version:** `staging-terms-draft-2026-07-28`

**Effective in staging:** 28 July 2026

## 1. About this environment

ETIKI staging is a non-production test environment for a service that connects
travelers with vetted local drivers for private transfers and day trips in
Georgia.

The staging operator may reset, correct, or remove test records without notice.
No trip displayed in this environment is offered for real-world performance,
and no sandbox transaction represents money owed by either party.

## 2. Who may use staging

Staging is for authorized testers. By using it, you agree to:

- enter only synthetic traveler, driver, vehicle, and trip information;
- use only payment credentials published for the configured test gateway;
- avoid uploading real identity documents, licences, agreements, or personal
  photographs;
- avoid relying on staging availability, messages, prices, routes, or dates for
  a real journey; and
- report unexpected behavior through the support channel supplied to testers.

## 3. Test booking flow

The staging booking flow is:

1. Choose a published route, travel date, pickup time, vehicle class, and any
   optional add-ons.
2. Review the fixed total, which is denominated in Georgian lari (GEL).
3. Provide synthetic contact and trip details and affirmatively accept the
   staging terms and privacy notice.
4. Continue to the configured payment-provider test checkout.
5. After the test payment is verified, the booking enters driver confirmation.
6. An eligible test driver may confirm. The normal confirmation window is
   60 minutes from payment verification.
7. If the booking is confirmed, staging sends the assigned driver's test
   details to the traveler contact channel.

A submitted request is not driver-confirmed merely because checkout was opened
or completed. The booking status and the confirmation message are authoritative.

## 4. Prices and test payments

The quote shown before checkout is the complete configured price for the
selected vehicle and add-ons. Payment records and receipts use GEL amounts.

Staging may use authorization, capture, reversal, or refund operations supplied
by the configured sandbox gateway. These operations have no real financial
value. Do not use a live card or production merchant credential.

## 5. Confirmation and availability

A requested driver is not committed until the booking status becomes
**Confirmed**. If a selected driver declines, every eligible driver declines, or
the confirmation window expires, the booking may end without confirmation.

The platform may prevent a test driver from accepting two confirmed bookings on
the same travel date. An administrator may reassign a confirmed staging booking
to another eligible test driver.

## 6. Cancellation and refunds

The cancellation policy page displays the refund tiers currently enforced by
the staging refund calculator.

- A traveler cancellation before driver confirmation receives a full test
  refund.
- A driver- or platform-caused cancellation receives a full test refund.
- A traveler cancellation after confirmation uses the configured
  time-before-pickup tiers displayed on the cancellation policy page.

The booking-management page shows the calculated refund before the traveler
confirms cancellation. A refund is processed through the configured test
gateway and has no real financial value.

## 7. Tester responsibilities

Provide internally consistent test information, keep account and signed-link
credentials private, and do not attempt to access another tester's records.
Do not submit unlawful, abusive, confidential, or real personal information in
free-text fields.

## 8. Accounts and signed links

Account credentials, email-verification links, booking-management links, and
review links are test credentials. Do not forward them. The operator may revoke
or invalidate them when staging is reset or test data is anonymized.

## 9. Service operation

Staging is supplied as-is for testing. Features may be unavailable during
deployments, data resets, provider maintenance, or fault-injection exercises.
The operator does not promise continuous availability or preservation of test
data.

## 10. Privacy

The staging privacy notice describes which test data the application processes,
which configured services may receive it, and how staging cleanup works. Do not
use the service if you cannot keep the submitted data synthetic.

## 11. Changes

The operator may replace this draft when staging behavior changes. A replacement
uses a new version identifier so new consent records refer to the matching
published text. Earlier staging consent records are not rewritten.
