import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';

import { TURNSTILE_ACTIONS, TurnstileApi, TurnstileRenderOptions } from './turnstile-api';
import { TurnstileLoader } from './turnstile-loader';
import { Turnstile } from './turnstile';

describe('Console Turnstile', () => {
  let options: TurnstileRenderOptions | undefined;
  let client: TurnstileApi;

  beforeEach(async () => {
    options = undefined;
    client = {
      render: vi.fn((_container, renderOptions) => {
        options = renderOptions;
        return 'widget-id';
      }),
      reset: vi.fn(),
      remove: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [Turnstile],
      providers: [
        {
          provide: TurnstileLoader,
          useValue: { load: () => Promise.resolve(client) },
        },
      ],
    }).compileComponents();
  });

  it.each([
    TURNSTILE_ACTIONS.authLogin,
    TURNSTILE_ACTIONS.authRegister,
    TURNSTILE_ACTIONS.authResendVerification,
  ])('renders the challenge with the %s action its form declares', async (action) => {
    const fixture = TestBed.createComponent(Turnstile);
    fixture.componentRef.setInput('siteKey', 'console-site-key');
    fixture.componentRef.setInput('action', action);
    fixture.detectChanges();

    await vi.waitFor(() => expect(options).toBeDefined());

    expect(options?.sitekey).toBe('console-site-key');
    expect(options?.action).toBe(action);
  });

  it('emits the solved token and clears it when the token expires', async () => {
    const fixture = TestBed.createComponent(Turnstile);
    fixture.componentRef.setInput('siteKey', 'console-site-key');
    fixture.componentRef.setInput('action', TURNSTILE_ACTIONS.authLogin);
    const tokens: string[] = [];
    fixture.componentInstance.tokenChange.subscribe((token) => tokens.push(token));
    fixture.detectChanges();

    await vi.waitFor(() => expect(options).toBeDefined());
    options?.callback('solved-token');
    options?.['expired-callback']();

    expect(tokens).toEqual(['solved-token', '']);
  });
});
