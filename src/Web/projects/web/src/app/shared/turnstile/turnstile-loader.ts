import { DOCUMENT } from '@angular/common';
import { inject, Injectable } from '@angular/core';

import { TurnstileApi } from './turnstile-api';

const SCRIPT_ID = 'cloudflare-turnstile-script';
const SCRIPT_URL = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';

type TurnstileWindow = Window & { turnstile?: TurnstileApi };

@Injectable({ providedIn: 'root' })
export class TurnstileLoader {
  private readonly document = inject(DOCUMENT);
  private loading?: Promise<TurnstileApi>;

  load(): Promise<TurnstileApi> {
    this.loading ??= this.loadOnce();
    return this.loading;
  }

  private loadOnce(): Promise<TurnstileApi> {
    const browserWindow = this.document.defaultView as TurnstileWindow | null;
    if (!browserWindow) {
      return Promise.reject(new Error('Turnstile requires a browser document.'));
    }
    if (browserWindow.turnstile) {
      return Promise.resolve(browserWindow.turnstile);
    }

    return new Promise<TurnstileApi>((resolve, reject) => {
      let script = this.document.getElementById(SCRIPT_ID) as HTMLScriptElement | null;
      if (!script) {
        script = this.document.createElement('script');
        script.id = SCRIPT_ID;
        script.src = SCRIPT_URL;
        script.async = true;
        script.defer = true;
      }

      script.addEventListener(
        'load',
        () => {
          if (browserWindow.turnstile) {
            resolve(browserWindow.turnstile);
          } else {
            reject(new Error('Turnstile loaded without exposing its client API.'));
          }
        },
        { once: true },
      );
      script.addEventListener('error', () => reject(new Error('Turnstile failed to load.')), {
        once: true,
      });

      if (!script.isConnected) {
        this.document.head.append(script);
      }
    });
  }
}
