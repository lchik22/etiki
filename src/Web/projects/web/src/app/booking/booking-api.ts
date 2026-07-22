import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface PublicRouteSummary {
  slug: string;
  titleEn: string;
}

export interface PublicRoutePrice {
  vehicleClassCode: string;
  vehicleClassNameEn: string;
  minPax: number;
  maxPax: number;
  priceTetri: number;
}

export interface PublicRouteDetail {
  slug: string;
  titleEn: string;
  prices: PublicRoutePrice[];
}

export interface PublicDriver {
  id: number;
  displayName: string;
  vehicles: { vehicleClassCode: string }[];
}

export interface PublicAddOn {
  code: string;
  nameEn: string;
  priceTetri: number;
  priceGel: string;
}

/**
 * Traveler-cancellation refund tiers as the API publishes them, measured in
 * notice before pickup. The cancellation page renders its table from these so
 * it states the thresholds the refund calculator applies, rather than a copy
 * that can drift from them.
 */
export interface CancellationPolicy {
  fullRefundHours: number;
  partialRefundHours: number;
  partialRefundPct: number;
}

/** Booking bounds published by the API; the server re-validates on submit. */
export interface BookingWindow {
  minLeadTimeHours: number;
  maxBookingHorizonDays: number;
  earliestTravelDate: string;
  latestTravelDate: string;
  cancellationPolicy: CancellationPolicy;
}

export interface BookingQuoteAddOn {
  code: string;
  nameEn: string;
  priceTetri: number;
}

export interface BookingQuote {
  routeTitleEn: string;
  vehicleClassNameEn: string;
  routePriceTetri: number;
  addOns: BookingQuoteAddOn[];
  totalTetri: number;
}

export interface BookingSubmitResult {
  publicCode: string;
  status: 'pending_payment';
  totalTetri: number;
  checkoutUrl: string;
}

export interface BookingRequest {
  routeSlug: string;
  travelDate: string;
  pickupTime: string;
  pickupText: string;
  dropoffText: string | null;
  vehicleClassCode: string;
  pax: number;
  addOnCodes: string[];
  flightNumber: string | null;
  notes: string | null;
  contactName: string;
  contactEmail: string;
  contactPhone: string;
  locale: 'en';
  dispatchMode: 'direct' | 'broadcast';
  directDriverId: number | null;
  acceptedTermsAndPrivacy: boolean;
  turnstileToken: string;
}

@Injectable({ providedIn: 'root' })
export class BookingApi {
  private readonly http = inject(HttpClient);

  routes(): Promise<PublicRouteSummary[]> {
    return firstValueFrom(this.http.get<PublicRouteSummary[]>('/api/v1/routes'));
  }

  route(slug: string): Promise<PublicRouteDetail> {
    return firstValueFrom(this.http.get<PublicRouteDetail>(`/api/v1/routes/${slug}`));
  }

  drivers(): Promise<PublicDriver[]> {
    return firstValueFrom(this.http.get<PublicDriver[]>('/api/v1/drivers'));
  }

  addOns(): Promise<PublicAddOn[]> {
    return firstValueFrom(this.http.get<PublicAddOn[]>('/api/v1/addons'));
  }

  bookingWindow(): Promise<BookingWindow> {
    return firstValueFrom(this.http.get<BookingWindow>('/api/v1/bookings/options'));
  }

  quote(request: BookingRequest): Promise<BookingQuote> {
    return firstValueFrom(
      this.http.post<BookingQuote>('/api/v1/bookings/quote', {
        routeSlug: request.routeSlug,
        travelDate: request.travelDate,
        pickupTime: request.pickupTime,
        vehicleClassCode: request.vehicleClassCode,
        pax: request.pax,
        addOnCodes: request.addOnCodes,
      }),
    );
  }

  submit(request: BookingRequest): Promise<BookingSubmitResult> {
    return firstValueFrom(this.http.post<BookingSubmitResult>('/api/v1/bookings', request));
  }
}
