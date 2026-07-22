import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ComplianceApi } from './compliance-api';

describe('ComplianceApi', () => {
  it('submits the exact traveler email for erasure', async () => {
    TestBed.configureTestingModule({
      providers: [ComplianceApi, provideHttpClient(), provideHttpClientTesting()],
    });
    const api = TestBed.inject(ComplianceApi);
    const http = TestBed.inject(HttpTestingController);

    const result = api.eraseTraveler('traveler@example.test');
    const request = http.expectOne('/api/v1/admin/compliance/traveler-erasures');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ email: 'traveler@example.test' });
    request.flush({
      id: 12,
      accountCount: 1,
      bookingCount: 2,
      reviewCount: 1,
      customTripRequestCount: 0,
      consentRecordCount: 4,
      emailLogCount: 3,
      atUtc: '2026-07-22T08:00:00Z',
    });

    await expect(result).resolves.toMatchObject({ id: 12, bookingCount: 2 });
    http.verify();
  });
});
