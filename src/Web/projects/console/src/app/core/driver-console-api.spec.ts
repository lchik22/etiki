import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { DriverConsoleApi } from './driver-console-api';

describe('DriverConsoleApi', () => {
  let api: DriverConsoleApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [DriverConsoleApi, provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(DriverConsoleApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('loads the authenticated driver trip page', async () => {
    const result = api.trips('history', 2, 10);
    const request = http.expectOne(
      (candidate) => candidate.url === '/api/v1/driver/trips',
    );
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('scope')).toBe('history');
    expect(request.request.params.get('page')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('10');
    request.flush({ total: 0, page: 2, pageSize: 10, items: [] });

    await expect(result).resolves.toEqual({ total: 0, page: 2, pageSize: 10, items: [] });
  });

  it('uses idempotent date endpoints for calendar changes', async () => {
    const block = api.blockDate('2026-08-12');
    const put = http.expectOne('/api/v1/driver/availability/2026-08-12');
    expect(put.request.method).toBe('PUT');
    put.flush(null);
    await expect(block).resolves.toBeNull();

    const unblock = api.unblockDate('2026-08-12');
    const remove = http.expectOne('/api/v1/driver/availability/2026-08-12');
    expect(remove.request.method).toBe('DELETE');
    remove.flush(null);
    await expect(unblock).resolves.toBeNull();
  });

  it('updates only the self-service profile fields', async () => {
    const body = { displayName: 'Nino', bioEn: null, languages: ['ka', 'en'] };
    const result = api.updateProfile(body);
    const request = http.expectOne('/api/v1/driver/profile');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual(body);
    request.flush({
      ...body,
      photo: null,
      status: 'active',
      email: 'driver@example.test',
      phone: null,
    });

    await expect(result).resolves.toMatchObject(body);
  });
});
