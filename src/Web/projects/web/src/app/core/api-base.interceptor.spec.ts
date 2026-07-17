import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { PLATFORM_ID, Provider } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { API_BASE_URL, apiBaseInterceptor } from './api-base.interceptor';

function setup(extra: Provider[]) {
  TestBed.configureTestingModule({
    providers: [
      ...extra,
      provideHttpClient(withInterceptors([apiBaseInterceptor])),
      provideHttpClientTesting(),
    ],
  });
  return {
    http: TestBed.inject(HttpClient),
    ctrl: TestBed.inject(HttpTestingController),
  };
}

describe('apiBaseInterceptor', () => {
  it('leaves relative /api requests untouched in the browser', () => {
    const { http, ctrl } = setup([
      { provide: PLATFORM_ID, useValue: 'browser' },
      { provide: API_BASE_URL, useValue: 'http://api:5080' },
    ]);
    http.get('/api/v1/routes').subscribe();
    ctrl.expectOne('/api/v1/routes').flush([]);
    ctrl.verify();
  });

  it('rewrites relative /api requests to the base origin on the server', () => {
    const { http, ctrl } = setup([
      { provide: PLATFORM_ID, useValue: 'server' },
      { provide: API_BASE_URL, useValue: 'http://api:5080' },
    ]);
    http.get('/api/v1/routes').subscribe();
    ctrl.expectOne('http://api:5080/api/v1/routes').flush([]);
    ctrl.verify();
  });

  it('leaves the request relative on the server when no base is configured', () => {
    const { http, ctrl } = setup([{ provide: PLATFORM_ID, useValue: 'server' }]);
    http.get('/api/v1/routes').subscribe();
    ctrl.expectOne('/api/v1/routes').flush([]);
    ctrl.verify();
  });

  it('does not rewrite non-api requests on the server', () => {
    const { http, ctrl } = setup([
      { provide: PLATFORM_ID, useValue: 'server' },
      { provide: API_BASE_URL, useValue: 'http://api:5080' },
    ]);
    http.get('/assets/logo.svg').subscribe();
    ctrl.expectOne('/assets/logo.svg').flush('');
    ctrl.verify();
  });
});
