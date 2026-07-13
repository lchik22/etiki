import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ManageBookingApi } from './manage-booking-api';

describe('ManageBookingApi', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [ManageBookingApi, provideHttpClient(), provideHttpClientTesting()],
    });
  });

  it('submits the view credential in the request body', async () => {
    const api = TestBed.inject(ManageBookingApi);
    const http = TestBed.inject(HttpTestingController);

    const result = api.view('view-token');
    const request = http.expectOne('/api/v1/bookings/manage/view');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ token: 'view-token' });
    request.flush({
      publicCode: 'GT-2026-000042',
      status: 'pending_confirmation',
      routeTitle: 'Test route',
      travelDate: '2026-09-12',
      pickupTime: '09:30:00',
      pickupText: 'Hotel lobby',
      dropoffText: null,
      vehicleClassName: 'Sedan',
      pax: 2,
      addOns: [],
      totalTetri: 25000,
      driver: null,
      canCancel: true,
      cancellationRefundTetri: 25000,
      cancelToken: 'cancel-token',
    });

    await expect(result).resolves.toMatchObject({
      publicCode: 'GT-2026-000042',
      cancelToken: 'cancel-token',
    });
    http.verify();
  });

  it('submits the separate cancellation credential in the request body', async () => {
    const api = TestBed.inject(ManageBookingApi);
    const http = TestBed.inject(HttpTestingController);

    const result = api.cancel('cancel-token');
    const request = http.expectOne('/api/v1/bookings/manage/cancel');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ token: 'cancel-token' });
    request.flush({
      publicCode: 'GT-2026-000042',
      status: 'cancelled_by_traveler',
      refundTetri: 25000,
    });

    await expect(result).resolves.toEqual({
      publicCode: 'GT-2026-000042',
      status: 'cancelled_by_traveler',
      refundTetri: 25000,
    });
    http.verify();
  });
});
