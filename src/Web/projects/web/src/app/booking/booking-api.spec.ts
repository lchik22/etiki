import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { BookingApi, BookingRequest } from './booking-api';

describe('BookingApi', () => {
  let api: BookingApi;
  let http: HttpTestingController;

  const request: BookingRequest = {
    routeSlug: 'test-route',
    travelDate: '2026-08-20',
    pickupTime: '09:00:00',
    pickupText: 'Hotel',
    dropoffText: null,
    vehicleClassCode: 'sedan',
    pax: 2,
    addOnCodes: [],
    flightNumber: null,
    notes: null,
    contactName: 'Traveler',
    contactEmail: 'traveler@example.test',
    contactPhone: '+995000000000',
    locale: 'en',
    dispatchMode: 'broadcast',
    directDriverId: null,
    turnstileToken: 'verified-token',
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [BookingApi, provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(BookingApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('quotes only the priced trip selection', async () => {
    const result = api.quote(request);
    const call = http.expectOne('/api/v1/bookings/quote');
    expect(call.request.body).toEqual({
      routeSlug: 'test-route',
      travelDate: '2026-08-20',
      pickupTime: '09:00:00',
      vehicleClassCode: 'sedan',
      pax: 2,
      addOnCodes: [],
    });
    call.flush({ totalTetri: 25000 });

    await expect(result).resolves.toMatchObject({ totalTetri: 25000 });
  });

  it('submits the verified booking request unchanged', async () => {
    const result = api.submit(request);
    const call = http.expectOne('/api/v1/bookings');
    expect(call.request.body).toEqual(request);
    call.flush({
      publicCode: 'GT-2026-000001',
      status: 'pending_confirmation',
      totalTetri: 25000,
      offerCount: 2,
    });

    await expect(result).resolves.toMatchObject({ publicCode: 'GT-2026-000001' });
  });
});
