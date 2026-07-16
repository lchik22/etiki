import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { DriversApi } from './drivers-api';

describe('DriversApi', () => {
  function setup(): { api: DriversApi; http: HttpTestingController } {
    TestBed.configureTestingModule({
      providers: [DriversApi, provideHttpClient(), provideHttpClientTesting()],
    });
    return {
      api: TestBed.inject(DriversApi),
      http: TestBed.inject(HttpTestingController),
    };
  }

  it('links an account by email and phone', async () => {
    const { api, http } = setup();

    const result = api.linkAccount(7, 'driver@example.test', '+995 555 111 222');
    const request = http.expectOne('/api/v1/admin/drivers/7/account');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      email: 'driver@example.test',
      phone: '+995 555 111 222',
    });
    request.flush({ id: 7, userId: 42, userEmail: 'driver@example.test' });

    await expect(result).resolves.toMatchObject({ userId: 42 });
    http.verify();
  });

  it('unlinks an account', async () => {
    const { api, http } = setup();

    const result = api.unlinkAccount(7);
    const request = http.expectOne('/api/v1/admin/drivers/7/account');
    expect(request.request.method).toBe('DELETE');
    request.flush({ id: 7, userId: null, userEmail: null });

    await expect(result).resolves.toMatchObject({ userId: null });
    http.verify();
  });
});
