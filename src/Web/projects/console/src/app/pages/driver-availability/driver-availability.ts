import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import {
  DriverAvailability,
  DriverConfirmedDate,
  DriverConsoleApi,
} from '../../core/driver-console-api';

interface CalendarDay {
  date: string;
  number: number;
}

function isoDate(year: number, month: number, day: number): string {
  return `${year.toString().padStart(4, '0')}-${(month + 1).toString().padStart(2, '0')}-${day
    .toString()
    .padStart(2, '0')}`;
}

function currentTbilisiMonth(): Date {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Tbilisi',
    year: 'numeric',
    month: 'numeric',
  }).formatToParts(new Date());
  const year = Number(parts.find((part) => part.type === 'year')?.value);
  const month = Number(parts.find((part) => part.type === 'month')?.value);
  return new Date(Date.UTC(year, month - 1, 1));
}

@Component({
  selector: 'app-driver-availability',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './driver-availability.html',
})
export class DriverAvailabilityPage {
  private readonly api = inject(DriverConsoleApi);

  protected readonly month = signal(currentTbilisiMonth());
  protected readonly availability = signal<DriverAvailability | null>(null);
  protected readonly loading = signal(true);
  protected readonly errorKey = signal<string | null>(null);
  protected readonly busyDate = signal<string | null>(null);

  protected readonly year = computed(() => this.month().getUTCFullYear());
  protected readonly monthNumber = computed(() => this.month().getUTCMonth() + 1);
  protected readonly days = computed<(CalendarDay | null)[]>(() => {
    const year = this.month().getUTCFullYear();
    const month = this.month().getUTCMonth();
    const dayCount = new Date(Date.UTC(year, month + 1, 0)).getUTCDate();
    const mondayOffset = (new Date(Date.UTC(year, month, 1)).getUTCDay() + 6) % 7;
    return [
      ...Array.from({ length: mondayOffset }, () => null),
      ...Array.from({ length: dayCount }, (_, index) => ({
        date: isoDate(year, month, index + 1),
        number: index + 1,
      })),
    ];
  });
  protected readonly blockedDates = computed(
    () => new Set(this.availability()?.blockedDates ?? []),
  );
  protected readonly confirmedByDate = computed(() => {
    const trips = new Map<string, DriverConfirmedDate>();
    for (const trip of this.availability()?.confirmedTrips ?? []) {
      trips.set(trip.date, trip);
    }
    return trips;
  });

  constructor() {
    void this.load();
  }

  protected async moveMonth(offset: number): Promise<void> {
    const current = this.month();
    this.month.set(
      new Date(Date.UTC(current.getUTCFullYear(), current.getUTCMonth() + offset, 1)),
    );
    await this.load();
  }

  protected async toggle(date: string): Promise<void> {
    if (this.busyDate() || this.confirmedByDate().has(date)) return;
    this.busyDate.set(date);
    this.errorKey.set(null);
    try {
      if (this.blockedDates().has(date)) {
        await this.api.unblockDate(date);
      } else {
        await this.api.blockDate(date);
      }
      await this.load(false);
    } catch (error) {
      this.errorKey.set(
        error instanceof HttpErrorResponse && error.status === 409
          ? 'driverAvailability.confirmedConflict'
          : 'common.error',
      );
    } finally {
      this.busyDate.set(null);
    }
  }

  protected dayClass(date: string): string {
    if (this.confirmedByDate().has(date)) {
      return 'border-emerald-300 bg-emerald-50 text-emerald-800';
    }
    if (this.blockedDates().has(date)) {
      return 'border-red-300 bg-red-50 text-red-700';
    }
    return 'border-gray-200 bg-white text-gray-700 hover:border-gray-400';
  }

  private async load(showLoading = true): Promise<void> {
    if (showLoading) this.loading.set(true);
    this.errorKey.set(null);
    const year = this.month().getUTCFullYear();
    const month = this.month().getUTCMonth();
    const from = isoDate(year, month, 1);
    const to = isoDate(year, month, new Date(Date.UTC(year, month + 1, 0)).getUTCDate());
    try {
      this.availability.set(await this.api.availability(from, to));
    } catch {
      this.errorKey.set('common.error');
    } finally {
      this.loading.set(false);
    }
  }
}
