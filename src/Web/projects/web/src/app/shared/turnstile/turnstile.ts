import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  input,
  OnDestroy,
  output,
  viewChild,
} from '@angular/core';

import { environment } from '../../../environments/environment';
import { TurnstileAction, TurnstileApi, TurnstileRenderOptions } from './turnstile-api';
import { TurnstileLoader } from './turnstile-loader';

/**
 * Renders the verification challenge for one public form. Each form passes its
 * own action, which the API checks against the endpoint receiving the token.
 */
@Component({
  selector: 'app-turnstile',
  template: '<div #container></div>',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Turnstile implements OnDestroy {
  readonly action = input.required<TurnstileAction>();
  readonly siteKey = input(environment.turnstileSiteKey);
  readonly tokenChange = output<string>();
  readonly unavailable = output<void>();

  private readonly container = viewChild.required<ElementRef<HTMLElement>>('container');
  private readonly loader = inject(TurnstileLoader);
  private client?: TurnstileApi;
  private widgetId?: string;
  private destroyed = false;

  constructor() {
    afterNextRender(() => void this.render());
  }

  reset(): void {
    this.tokenChange.emit('');
    if (this.client && this.widgetId) {
      this.client.reset(this.widgetId);
    }
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    if (this.client && this.widgetId) {
      this.client.remove(this.widgetId);
    }
  }

  private async render(): Promise<void> {
    if (!this.siteKey()) {
      this.unavailable.emit();
      return;
    }

    try {
      const client = await this.loader.load();
      if (this.destroyed) {
        return;
      }

      const clearToken = () => this.tokenChange.emit('');
      const options: TurnstileRenderOptions = {
        sitekey: this.siteKey(),
        action: this.action(),
        callback: (token) => this.tokenChange.emit(token),
        'expired-callback': clearToken,
        'timeout-callback': clearToken,
        'error-callback': () => {
          clearToken();
          this.unavailable.emit();
        },
      };

      this.client = client;
      this.widgetId = client.render(this.container().nativeElement, options);
    } catch {
      if (!this.destroyed) {
        this.unavailable.emit();
      }
    }
  }
}
