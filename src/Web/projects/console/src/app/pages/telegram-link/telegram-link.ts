import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { TelegramApi, TelegramLink } from '../../core/telegram-api';

@Component({
  selector: 'app-telegram-link',
  imports: [DatePipe, TranslocoPipe],
  templateUrl: './telegram-link.html',
})
export class TelegramLinkPage {
  private readonly telegram = inject(TelegramApi);

  protected readonly link = signal<TelegramLink | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal(false);

  protected async issueLink(): Promise<void> {
    if (this.loading()) return;
    this.loading.set(true);
    this.error.set(false);
    try {
      this.link.set(await this.telegram.issueLink());
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }
}
