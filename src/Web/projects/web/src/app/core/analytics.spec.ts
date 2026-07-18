import { PLATFORM_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { environment } from '../../environments/environment';
import { Analytics } from './analytics';

const SCRIPT_ID = 'umami-analytics-script';

type TrackWindow = Window & { umami?: { track: (name: string, data?: unknown) => void } };

describe('Analytics', () => {
  let original: { url: string; id: string };

  beforeEach(() => {
    original = { url: environment.umamiScriptUrl, id: environment.umamiWebsiteId };
    document.getElementById(SCRIPT_ID)?.remove();
    delete (window as TrackWindow).umami;
  });

  afterEach(() => {
    environment.umamiScriptUrl = original.url;
    environment.umamiWebsiteId = original.id;
    document.getElementById(SCRIPT_ID)?.remove();
    delete (window as TrackWindow).umami;
  });

  function create(platform: 'browser' | 'server'): Analytics {
    TestBed.configureTestingModule({
      providers: [Analytics, { provide: PLATFORM_ID, useValue: platform }],
    });
    return TestBed.inject(Analytics);
  }

  it('does nothing on the render server even when configured', () => {
    environment.umamiScriptUrl = 'https://analytics.example/script.js';
    environment.umamiWebsiteId = 'site-1';
    const calls: string[] = [];
    (window as TrackWindow).umami = { track: (name) => calls.push(name) };

    const analytics = create('server');
    analytics.init();
    analytics.track('view_route');

    expect(document.getElementById(SCRIPT_ID)).toBeNull();
    expect(calls).toEqual([]);
  });

  it('stays inert in the browser until configured', () => {
    environment.umamiScriptUrl = '';
    environment.umamiWebsiteId = '';

    const analytics = create('browser');
    analytics.init();

    expect(document.getElementById(SCRIPT_ID)).toBeNull();
  });

  it('loads the tracker once with the configured website id', () => {
    environment.umamiScriptUrl = 'https://analytics.example/script.js';
    environment.umamiWebsiteId = 'site-1';

    const analytics = create('browser');
    analytics.init();
    analytics.init();

    const scripts = document.querySelectorAll<HTMLScriptElement>(`#${SCRIPT_ID}`);
    expect(scripts.length).toBe(1);
    expect(scripts[0].getAttribute('data-website-id')).toBe('site-1');
    expect(scripts[0].src).toContain('https://analytics.example/script.js');
  });

  it('queues events fired before the tracker loads and flushes them in order', () => {
    environment.umamiScriptUrl = 'https://analytics.example/script.js';
    environment.umamiWebsiteId = 'site-1';
    const calls: [string, unknown][] = [];

    const analytics = create('browser');
    analytics.init();
    analytics.track('view_route', { route: 'kazbegi' });

    // Simulate the tracker script becoming available, then firing its load event.
    (window as TrackWindow).umami = { track: (name, data) => calls.push([name, data]) };
    document.getElementById(SCRIPT_ID)!.dispatchEvent(new Event('load'));

    analytics.track('submit_booking', { route: 'kazbegi', vehicleClass: 'sedan' });

    expect(calls).toEqual([
      ['view_route', { route: 'kazbegi' }],
      ['submit_booking', { route: 'kazbegi', vehicleClass: 'sedan' }],
    ]);
  });
});
