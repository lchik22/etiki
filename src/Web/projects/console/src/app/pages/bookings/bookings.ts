import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminBookingList, AdminBookingStatus } from '../../core/api-types';
import { BookingsApi } from '../../core/bookings-api';
import { formatGel, formatLocalDate, formatLocalTime, problemMessage } from '../../core/format';

@Component({
  selector: 'app-bookings',
  imports: [FormsModule, RouterLink, TranslocoPipe],
  templateUrl: './bookings.html',
})
export class BookingsPage {
  private readonly api = inject(BookingsApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly statuses: AdminBookingStatus[] = [
    'pending_payment',
    'pending_confirmation',
    'confirmed',
    'declined',
    'expired',
    'abandoned',
    'cancelled_by_traveler',
    'cancelled_by_driver',
    'completed',
  ];

  protected status: '' | AdminBookingStatus = '';
  protected dateFrom = '';
  protected dateTo = '';
  protected readonly result = signal<AdminBookingList | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly page = signal(1);
  protected readonly totalPages = computed(() => {
    const result = this.result();
    return result ? Math.max(1, Math.ceil(result.total / result.pageSize)) : 1;
  });

  protected readonly formatGel = formatGel;
  protected readonly formatLocalTime = formatLocalTime;

  constructor() {
    void this.load();
  }

  protected formatDate(value: string): string {
    return formatLocalDate(value, this.transloco.getActiveLang());
  }

  protected async applyFilters(): Promise<void> {
    this.page.set(1);
    await this.load();
  }

  protected async goToPage(page: number): Promise<void> {
    this.page.set(page);
    await this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.result.set(
        await this.api.list({
          status: this.status || undefined,
          dateFrom: this.dateFrom || undefined,
          dateTo: this.dateTo || undefined,
          page: this.page(),
          pageSize: 20,
        }),
      );
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
