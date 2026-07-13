import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';

import { BookingTurnstile } from './booking-turnstile';
import { TurnstileApi, TurnstileRenderOptions } from './turnstile-api';
import { TurnstileLoader } from './turnstile-loader';

describe('BookingTurnstile', () => {
  let options: TurnstileRenderOptions | undefined;
  let client: TurnstileApi;

  beforeEach(async () => {
    client = {
      render: vi.fn((_container, renderOptions) => {
        options = renderOptions;
        return 'widget-id';
      }),
      reset: vi.fn(),
      remove: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [BookingTurnstile],
      providers: [
        {
          provide: TurnstileLoader,
          useValue: { load: () => Promise.resolve(client) },
        },
      ],
    }).compileComponents();
  });

  it('renders the booking challenge with the booking_submit action', async () => {
    const fixture = TestBed.createComponent(BookingTurnstile);
    fixture.componentRef.setInput('siteKey', 'public-site-key');
    fixture.detectChanges();

    await vi.waitFor(() => expect(options).toBeDefined());

    expect(options?.sitekey).toBe('public-site-key');
    expect(options?.action).toBe('booking_submit');
  });

  it('emits the solved token and clears it when the token expires', async () => {
    const fixture = TestBed.createComponent(BookingTurnstile);
    fixture.componentRef.setInput('siteKey', 'public-site-key');
    const tokens: string[] = [];
    fixture.componentInstance.tokenChange.subscribe((token) => tokens.push(token));
    fixture.detectChanges();

    await vi.waitFor(() => expect(options).toBeDefined());
    options?.callback('solved-token');
    options?.['expired-callback']();

    expect(tokens).toEqual(['solved-token', '']);
  });
});
