import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { CatalogApi } from './catalog-api';

describe('CatalogApi', () => {
  let api: CatalogApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [CatalogApi, provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(CatalogApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists published routes', async () => {
    const result = api.routes();
    const call = http.expectOne('/api/v1/routes');
    expect(call.request.method).toBe('GET');
    call.flush([]);
    await expect(result).resolves.toEqual([]);
  });

  it('narrows the list to a theme tag when given one', () => {
    void api.routes('wine');
    const call = http.expectOne((r) => r.url === '/api/v1/routes');
    expect(call.request.params.get('tag')).toBe('wine');
    call.flush([]);
  });

  it('requests a route by url-encoded slug', () => {
    void api.route('kazbegi day');
    const call = http.expectOne('/api/v1/routes/kazbegi%20day');
    expect(call.request.method).toBe('GET');
    call.flush(null);
  });

  it('lists active drivers', () => {
    void api.drivers();
    http.expectOne('/api/v1/drivers').flush([]);
  });

  it('requests a single driver profile by id', async () => {
    const result = api.driver(42);
    const call = http.expectOne('/api/v1/drivers/42');
    expect(call.request.method).toBe('GET');
    call.flush({ id: 42, displayName: 'Giorgi', vehicles: [] });

    await expect(result).resolves.toMatchObject({ id: 42, displayName: 'Giorgi' });
  });
});
