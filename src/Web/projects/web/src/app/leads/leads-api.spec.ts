import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { CustomTripRequest, DriverApplicationRequest, LeadsApi } from './leads-api';

describe('LeadsApi', () => {
  let api: LeadsApi;
  let http: HttpTestingController;

  const customTrip: CustomTripRequest = {
    name: 'Ada Traveler',
    email: 'ada@example.test',
    phone: '+995500000001',
    description: 'Five days across Svaneti, ending in Batumi.',
    dateFrom: '2026-09-01',
    dateTo: '2026-09-05',
    pax: 3,
    budgetTetri: 150_000,
    turnstileToken: 'verified-token',
  };

  const driverApplication: DriverApplicationRequest = {
    name: 'Giorgi Driver',
    email: 'giorgi@example.test',
    phone: '+995500000002',
    city: 'Tbilisi',
    vehicleDesc: '2019 Toyota Land Cruiser, 6 seats.',
    languages: 'Georgian, English',
    turnstileToken: 'verified-token',
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [LeadsApi, provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(LeadsApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('submits the verified custom trip request unchanged', async () => {
    const result = api.submitCustomTrip(customTrip);
    const call = http.expectOne('/api/v1/custom-trip-requests');
    expect(call.request.method).toBe('POST');
    expect(call.request.body).toEqual(customTrip);
    call.flush(null, { status: 202, statusText: 'Accepted' });

    await expect(result).resolves.toBeNull();
  });

  it('submits a custom trip request with no dates, party size, or budget', async () => {
    const result = api.submitCustomTrip({
      ...customTrip,
      dateFrom: null,
      dateTo: null,
      pax: null,
      budgetTetri: null,
    });
    const call = http.expectOne('/api/v1/custom-trip-requests');
    expect(call.request.body).toMatchObject({
      dateFrom: null,
      dateTo: null,
      pax: null,
      budgetTetri: null,
    });
    call.flush(null, { status: 202, statusText: 'Accepted' });

    await expect(result).resolves.toBeNull();
  });

  it('submits the verified driver application unchanged', async () => {
    const result = api.submitDriverApplication(driverApplication);
    const call = http.expectOne('/api/v1/driver-applications');
    expect(call.request.method).toBe('POST');
    expect(call.request.body).toEqual(driverApplication);
    call.flush(null, { status: 202, statusText: 'Accepted' });

    await expect(result).resolves.toBeNull();
  });
});
