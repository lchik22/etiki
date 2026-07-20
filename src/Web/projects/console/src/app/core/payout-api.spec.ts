import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { PayoutApi } from './payout-api';

describe('PayoutApi', () => {
  let api: PayoutApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [PayoutApi, provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(PayoutApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('loads the selected payout status page', async () => {
    const result = api.list('pending', 2, 10);
    const request = http.expectOne((candidate) => candidate.url === '/api/v1/admin/payouts');
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('status')).toBe('pending');
    expect(request.request.params.get('page')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('10');
    request.flush({ total: 0, page: 2, pageSize: 10, items: [] });

    await expect(result).resolves.toEqual({ total: 0, page: 2, pageSize: 10, items: [] });
  });

  it('marks a payout with its external settlement reference', async () => {
    const result = api.markPaid(17, 'BANK-17');
    const request = http.expectOne('/api/v1/admin/payouts/17/mark-paid');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ bankReference: 'BANK-17' });
    request.flush({
      id: 17,
      status: 'paid',
      bankReference: 'BANK-17',
      paidAtUtc: '2026-07-20T10:00:00Z',
    });

    await expect(result).resolves.toMatchObject({ id: 17, status: 'paid' });
  });
});
