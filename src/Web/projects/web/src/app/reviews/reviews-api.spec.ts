import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ReviewsApi } from './reviews-api';

describe('ReviewsApi', () => {
  it('keeps the emailed credential in the POST body', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const api = TestBed.inject(ReviewsApi);
    const http = TestBed.inject(HttpTestingController);

    const submitted = api.submit({ token: 'secret-token', rating: 5, text: 'Excellent trip.' });
    const request = http.expectOne('/api/v1/reviews');

    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      token: 'secret-token',
      rating: 5,
      text: 'Excellent trip.',
    });
    request.flush(null);
    await submitted;
  });
});
