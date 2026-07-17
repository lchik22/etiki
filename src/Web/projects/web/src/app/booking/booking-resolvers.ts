import { inject } from '@angular/core';
import { ResolveFn } from '@angular/router';

import { BookingApi, CancellationPolicy } from './booking-api';

/**
 * Resolves the published cancellation tiers before activation, so the refund
 * table is in the server-rendered HTML of an indexable page.
 *
 * An outage resolves to null and the page states that the tiers are
 * unavailable. Rendering nothing is the only safe failure here: a table of
 * fallback numbers would be a refund promise nobody checked.
 */
export const cancellationPolicyResolver: ResolveFn<CancellationPolicy | null> = async () => {
  try {
    return (await inject(BookingApi).bookingWindow()).cancellationPolicy;
  } catch {
    return null;
  }
};
