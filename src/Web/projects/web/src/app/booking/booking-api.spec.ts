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
    acceptedTermsAndPrivacy: true,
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

  it('lists active add-ons', async () => {
    const result = api.addOns();
    const call = http.expectOne('/api/v1/addons');
    expect(call.request.method).toBe('GET');
    call.flush([{ code: 'wifi', nameEn: 'Wi-Fi', priceTetri: 500, priceGel: '5.00' }]);

    await expect(result).resolves.toMatchObject([{ code: 'wifi' }]);
  });

  it('reads the booking window the date picker mirrors', async () => {
    const result = api.bookingWindow();
    const call = http.expectOne('/api/v1/bookings/options');
    expect(call.request.method).toBe('GET');
    call.flush({
      minLeadTimeHours: 24,
      maxBookingHorizonDays: 180,
      earliestTravelDate: '2026-08-01',
      latestTravelDate: '2027-01-25',
    });

    await expect(result).resolves.toMatchObject({ earliestTravelDate: '2026-08-01' });
  });

  it('sends the selected add-on codes with the quote', async () => {
    const result = api.quote({ ...request, addOnCodes: ['wifi', 'child-seat'] });
    const call = http.expectOne('/api/v1/bookings/quote');
    expect(call.request.body.addOnCodes).toEqual(['wifi', 'child-seat']);
    call.flush({ totalTetri: 26500 });

    await expect(result).resolves.toMatchObject({ totalTetri: 26500 });
  });

  it('submits the verified booking request unchanged', async () => {
    const result = api.submit(request);
    const call = http.expectOne('/api/v1/bookings');
    expect(call.request.body).toEqual(request);
    call.flush({
      publicCode: 'GT-2026-000001',
      status: 'pending_payment',
      totalTetri: 25000,
      checkoutUrl: '/api/v1/payments/fake/checkout/42',
    });

    await expect(result).resolves.toMatchObject({
      publicCode: 'GT-2026-000001',
      checkoutUrl: '/api/v1/payments/fake/checkout/42',
    });
  });
});
