import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { toDataURL } from 'qrcode';

import { TelegramApi, TelegramLink } from '../../core/telegram-api';

@Component({
  selector: 'app-telegram-link',
  imports: [DatePipe, TranslocoPipe],
  templateUrl: './telegram-link.html',
})
export class TelegramLinkPage {
  private readonly telegram = inject(TelegramApi);

  protected readonly link = signal<TelegramLink | null>(null);
  protected readonly qrDataUrl = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal(false);

  protected async issueLink(): Promise<void> {
    if (this.loading()) return;
    this.loading.set(true);
    this.error.set(false);
    try {
      const link = await this.telegram.issueLink();
      // The QR embeds a one-time secret, so it is rendered locally and never
      // sent to an external image service. If encoding fails the direct link
      // button still completes the flow, so the failure is not surfaced.
      this.qrDataUrl.set(await toDataURL(link.url, { width: 240, margin: 1 }).catch(() => null));
      this.link.set(link);
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }
}
