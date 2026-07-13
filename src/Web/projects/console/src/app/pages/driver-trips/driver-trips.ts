import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import {
  BookingStatus,
  DriverConsoleApi,
  DriverTripList,
} from '../../core/driver-console-api';
import { formatLocalDate, formatLocalTime } from '../../core/format';

@Component({
  selector: 'app-driver-trips',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './driver-trips.html',
})
export class DriverTripsPage {
  private readonly api = inject(DriverConsoleApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly result = signal<DriverTripList | null>(null);
  protected readonly scope = signal<'upcoming' | 'history'>('upcoming');
  protected readonly page = signal(1);
  protected readonly loading = signal(true);
  protected readonly error = signal(false);
  protected readonly totalPages = computed(() => {
    const result = this.result();
    return result ? Math.max(1, Math.ceil(result.total / result.pageSize)) : 1;
  });

  constructor() {
    void this.load();
  }

  protected async chooseScope(scope: 'upcoming' | 'history'): Promise<void> {
    if (scope === this.scope()) return;
    this.scope.set(scope);
    this.page.set(1);
    await this.load();
  }

  protected async goToPage(page: number): Promise<void> {
    this.page.set(page);
    await this.load();
  }

  protected date(value: string): string {
    return formatLocalDate(value, this.transloco.getActiveLang());
  }

  protected time(value: string): string {
    return formatLocalTime(value);
  }

  protected statusClass(status: BookingStatus): string {
    return {
      pending_payment: 'bg-amber-50 text-amber-700',
      pending_confirmation: 'bg-amber-50 text-amber-700',
      confirmed: 'bg-emerald-50 text-emerald-700',
      declined: 'bg-red-50 text-red-700',
      expired: 'bg-gray-100 text-gray-600',
      abandoned: 'bg-gray-100 text-gray-600',
      cancelled_by_traveler: 'bg-red-50 text-red-700',
      cancelled_by_driver: 'bg-red-50 text-red-700',
      completed: 'bg-blue-50 text-blue-700',
    }[status];
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(false);
    try {
      this.result.set(await this.api.trips(this.scope(), this.page()));
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }
}
