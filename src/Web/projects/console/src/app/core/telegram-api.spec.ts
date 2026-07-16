import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { TelegramApi } from './telegram-api';

describe('TelegramApi', () => {
  it('issues a one-time driver link', async () => {
    TestBed.configureTestingModule({
      providers: [TelegramApi, provideHttpClient(), provideHttpClientTesting()],
    });
    const api = TestBed.inject(TelegramApi);
    const http = TestBed.inject(HttpTestingController);

    const result = api.issueLink();
    const request = http.expectOne('/api/v1/driver/telegram-link');
    expect(request.request.method).toBe('POST');
    request.flush({
      url: 'https://t.me/test_bot?start=link_code',
      expiresAtUtc: '2026-12-05T10:00:00Z',
    });

    await expect(result).resolves.toEqual({
      url: 'https://t.me/test_bot?start=link_code',
      expiresAtUtc: '2026-12-05T10:00:00Z',
    });
    http.verify();
  });

  it('reports link status through the shared signal', async () => {
    TestBed.configureTestingModule({
      providers: [TelegramApi, provideHttpClient(), provideHttpClientTesting()],
    });
    const api = TestBed.inject(TelegramApi);
    const http = TestBed.inject(HttpTestingController);
    expect(api.linked()).toBeNull();

    const result = api.refreshStatus();
    const request = http.expectOne('/api/v1/driver/telegram-link');
    expect(request.request.method).toBe('GET');
    request.flush({ linked: true });

    await expect(result).resolves.toBe(true);
    expect(api.linked()).toBe(true);
    http.verify();
  });
});
