import { DOCUMENT, isPlatformBrowser } from '@angular/common';
import { inject, Injectable, PLATFORM_ID } from '@angular/core';

import { environment } from '../../environments/environment';

/** The subset of the cookieless tracker's browser API this app calls. */
interface UmamiTracker {
  track(eventName: string, eventData?: Record<string, unknown>): void;
}

type UmamiWindow = Window & { umami?: UmamiTracker };

const SCRIPT_ID = 'umami-analytics-script';

/**
 * Records conversion-funnel events in the self-hosted, cookieless analytics
 * backend. The tracker script runs only in the browser; on the render server,
 * and whenever the script URL or website id is unset, every method is a no-op,
 * so callers fire events unconditionally even from code that also runs during
 * server rendering.
 */
@Injectable({ providedIn: 'root' })
export class Analytics {
  private readonly document = inject(DOCUMENT);
  private readonly enabled =
    isPlatformBrowser(inject(PLATFORM_ID)) &&
    !!environment.umamiScriptUrl &&
    !!environment.umamiWebsiteId;
  /** Events fired before the tracker script finishes loading, flushed on load. */
  private readonly pending: [string, Record<string, unknown> | undefined][] = [];
  private ready = false;

  /**
   * Loads the tracker once. Page views come from the script itself; this app
   * additionally reports the named funnel events. Safe to call during startup —
   * it does nothing on the server or without configuration.
   */
  init(): void {
    if (!this.enabled || this.document.getElementById(SCRIPT_ID)) {
      return;
    }
    const script = this.document.createElement('script');
    script.id = SCRIPT_ID;
    script.src = environment.umamiScriptUrl;
    script.async = true;
    script.setAttribute('data-website-id', environment.umamiWebsiteId);
    script.addEventListener(
      'load',
      () => {
        this.ready = true;
        for (const [name, data] of this.pending.splice(0)) {
          this.send(name, data);
        }
      },
      { once: true },
    );
    this.document.head.append(script);
  }

  /** Reports one funnel event, queued until the tracker has loaded. */
  track(eventName: string, eventData?: Record<string, unknown>): void {
    if (!this.enabled) {
      return;
    }
    if (this.ready) {
      this.send(eventName, eventData);
    } else {
      this.pending.push([eventName, eventData]);
    }
  }

  private send(eventName: string, eventData?: Record<string, unknown>): void {
    (this.document.defaultView as UmamiWindow | null)?.umami?.track(eventName, eventData);
  }
}
