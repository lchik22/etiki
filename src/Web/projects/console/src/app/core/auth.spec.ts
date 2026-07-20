import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { AuthService } from './auth';

describe('AuthService.homeUrl', () => {
  async function signIn(roles: string[]): Promise<AuthService> {
    TestBed.configureTestingModule({
      providers: [AuthService, provideHttpClient(), provideHttpClientTesting()],
    });
    const auth = TestBed.inject(AuthService);
    const http = TestBed.inject(HttpTestingController);

    const done = auth.logIn('user@example.test', 'secret', 'verified-token');
    const request = http.expectOne('/api/v1/auth/login');
    expect(request.request.body).toEqual({
      email: 'user@example.test',
      password: 'secret',
      turnstileToken: 'verified-token',
    });
    request.flush({
      accessToken: 'token',
      expiresAtUtc: '2026-12-05T10:00:00Z',
      user: { id: 1, email: 'user@example.test', roles },
    });
    await done;
    return auth;
  }

  it('routes an admin to the workspace root', async () => {
    const auth = await signIn(['Admin']);
    expect(auth.homeUrl()).toBe('/');
  });

  it('routes a driver to their trips', async () => {
    const auth = await signIn(['Driver']);
    expect(auth.homeUrl()).toBe('/driver/trips');
  });

  it('routes a signed-in account without a console role to the holding page', async () => {
    // A freshly registered driver holds only the Traveler role until an admin
    // links the account; this must not resolve back to /login (redirect loop).
    const auth = await signIn(['Traveler']);
    expect(auth.homeUrl()).toBe('/pending');
  });

  it('routes an anonymous visitor to login', () => {
    TestBed.configureTestingModule({
      providers: [AuthService, provideHttpClient(), provideHttpClientTesting()],
    });
    expect(TestBed.inject(AuthService).homeUrl()).toBe('/login');
  });
});
