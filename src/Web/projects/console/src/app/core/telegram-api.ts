import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface TelegramLink {
  url: string;
  expiresAtUtc: string;
}

@Injectable({ providedIn: 'root' })
export class TelegramApi {
  private readonly http = inject(HttpClient);

  issueLink(): Promise<TelegramLink> {
    return firstValueFrom(
      this.http.post<TelegramLink>('/api/v1/driver/telegram-link', {}),
    );
  }
}
