import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export type DisplayCurrencyCode = 'GEL' | 'USD' | 'EUR';

interface FxRateResponse {
  currencyCode: string;
  gelPerUnit: number;
}

interface FxRatesResponse {
  rateDate: string | null;
  rates: FxRateResponse[];
}

const SYMBOLS: Readonly<Record<DisplayCurrencyCode, string>> = {
  GEL: '₾',
  USD: '$',
  EUR: '€',
};

/** Converts stored GEL tetri for presentation without changing the charged amount. */
@Injectable({ providedIn: 'root' })
export class DisplayCurrency {
  private readonly http = inject(HttpClient);
  private readonly rates = signal<Partial<Record<DisplayCurrencyCode, number>>>({});
  private loadPromise: Promise<void> | null = null;

  readonly selected = signal<DisplayCurrencyCode>('GEL');
  readonly rateDate = signal<string | null>(null);

  load(): Promise<void> {
    this.loadPromise ??= this.fetchRates();
    return this.loadPromise;
  }

  isAvailable(code: DisplayCurrencyCode): boolean {
    return code === 'GEL' || this.rates()[code] !== undefined;
  }

  select(code: string): void {
    if ((code === 'GEL' || code === 'USD' || code === 'EUR') && this.isAvailable(code)) {
      this.selected.set(code);
    }
  }

  format(tetri: number): string {
    const code = this.selected();
    const gelAmount = tetri / 100;
    const rate = code === 'GEL' ? 1 : this.rates()[code];
    const amount = rate ? gelAmount / rate : gelAmount;
    return `${SYMBOLS[rate ? code : 'GEL']}${amount.toFixed(2)}`;
  }

  private async fetchRates(): Promise<void> {
    try {
      const response = await firstValueFrom(this.http.get<FxRatesResponse>('/api/v1/fx-rates'));
      const nextRates: Partial<Record<DisplayCurrencyCode, number>> = {};
      for (const rate of response.rates) {
        if (
          (rate.currencyCode === 'USD' || rate.currencyCode === 'EUR') &&
          Number.isFinite(rate.gelPerUnit) &&
          rate.gelPerUnit > 0
        ) {
          nextRates[rate.currencyCode] = rate.gelPerUnit;
        }
      }

      if (nextRates.USD !== undefined && nextRates.EUR !== undefined) {
        this.rates.set(nextRates);
        this.rateDate.set(response.rateDate);
      }
    } catch {
      // Display-rate availability must never block the canonical GEL experience.
      this.loadPromise = null;
    }
  }
}
