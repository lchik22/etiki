import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { toDataURL } from 'qrcode';

import { TelegramApi, TelegramLink } from '../../core/telegram-api';

const STATUS_POLL_MS = 3000;

@Component({
  selector: 'app-telegram-link',
  imports: [DatePipe, TranslocoPipe],
  templateUrl: './telegram-link.html',
})
export class TelegramLinkPage {
  private readonly telegram = inject(TelegramApi);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly link = signal<TelegramLink | null>(null);
  protected readonly qrDataUrl = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal(false);
  protected readonly linked = this.telegram.linked;

  private pollTimer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    void this.telegram.refreshStatus().catch(() => undefined);
    this.destroyRef.onDestroy(() => this.stopPolling());
  }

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
      this.startPolling(new Date(link.expiresAtUtc));
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }

  // Watches for the scan landing on the backend while the code is still
  // redeemable, so the page flips to the connected state without a reload.
  private startPolling(expiresAt: Date): void {
    this.stopPolling();
    this.pollTimer = setInterval(async () => {
      if (Date.now() > expiresAt.getTime()) {
        this.stopPolling();
        return;
      }
      const linked = await this.telegram.refreshStatus().catch(() => null);
      if (linked) {
        this.stopPolling();
        this.link.set(null);
        this.qrDataUrl.set(null);
      }
    }, STATUS_POLL_MS);
  }

  private stopPolling(): void {
    if (this.pollTimer !== null) {
      clearInterval(this.pollTimer);
      this.pollTimer = null;
    }
  }
}
