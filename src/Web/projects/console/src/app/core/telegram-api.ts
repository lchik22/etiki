import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface TelegramLink {
  url: string;
  expiresAtUtc: string;
}

export interface TelegramLinkStatus {
  linked: boolean;
}

@Injectable({ providedIn: 'root' })
export class TelegramApi {
  private readonly http = inject(HttpClient);

  // Shared between the driver shell and the link page so the reminder
  // banner clears the moment either of them observes the link landing.
  readonly linked = signal<boolean | null>(null);

  issueLink(): Promise<TelegramLink> {
    return firstValueFrom(
      this.http.post<TelegramLink>('/api/v1/driver/telegram-link', {}),
    );
  }

  async refreshStatus(): Promise<boolean> {
    const status = await firstValueFrom(
      this.http.get<TelegramLinkStatus>('/api/v1/driver/telegram-link'),
    );
    this.linked.set(status.linked);
    return status.linked;
  }
}
