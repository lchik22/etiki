import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { BookingsApi } from './bookings-api';

describe('BookingsApi', () => {
  let api: BookingsApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [BookingsApi, provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(BookingsApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends board filters as query parameters', async () => {
    const result = api.list({
      status: 'confirmed',
      dateFrom: '2026-08-01',
      dateTo: '2026-08-31',
      page: 2,
      pageSize: 20,
    });
    const request = http.expectOne((candidate) => candidate.url === '/api/v1/admin/bookings');
    expect(request.request.params.get('status')).toBe('confirmed');
    expect(request.request.params.get('dateFrom')).toBe('2026-08-01');
    expect(request.request.params.get('dateTo')).toBe('2026-08-31');
    expect(request.request.params.get('page')).toBe('2');
    request.flush({ total: 0, page: 2, pageSize: 20, items: [] });

    await expect(result).resolves.toMatchObject({ page: 2, items: [] });
  });

  it('uses explicit workflow endpoints for reassignment and cancellation', async () => {
    const reassign = api.reassign(12, 9);
    const reassignRequest = http.expectOne('/api/v1/admin/bookings/12/reassign');
    expect(reassignRequest.request.body).toEqual({ driverId: 9 });
    reassignRequest.flush({ id: 12 });
    await reassign;

    const body = {
      cause: 'traveler' as const,
      reason: 'Approved exception',
      refundOverrideTetri: 5000,
    };
    const cancel = api.cancel(12, body);
    const cancelRequest = http.expectOne('/api/v1/admin/bookings/12/cancel');
    expect(cancelRequest.request.body).toEqual(body);
    cancelRequest.flush({ refundTetri: 5000, booking: { id: 12 } });
    await cancel;
  });

  it('loads and creates booking refunds through the admin refund endpoint', async () => {
    const refunds = api.refunds(12);
    const getRequest = http.expectOne('/api/v1/admin/bookings/12/refunds');
    expect(getRequest.request.method).toBe('GET');
    getRequest.flush({ paymentId: 4, refunds: [] });
    await refunds;

    const create = api.refund(12, 5000, 'Approved service refund');
    const postRequest = http.expectOne('/api/v1/admin/bookings/12/refunds');
    expect(postRequest.request.method).toBe('POST');
    expect(postRequest.request.body).toEqual({
      amountTetri: 5000,
      reason: 'Approved service refund',
    });
    postRequest.flush({ paymentId: 4, refunds: [{ id: 7 }] });
    await create;
  });
});
