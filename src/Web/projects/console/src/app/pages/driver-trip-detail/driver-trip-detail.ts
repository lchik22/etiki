import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { DriverConsoleApi, DriverTripDetail } from '../../core/driver-console-api';
import { formatGel, formatLocalDate, formatLocalTime } from '../../core/format';

@Component({
  selector: 'app-driver-trip-detail',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './driver-trip-detail.html',
})
export class DriverTripDetailPage {
  private readonly api = inject(DriverConsoleApi);
  private readonly transloco = inject(TranslocoService);
  private readonly tripId = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly trip = signal<DriverTripDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal(false);
  protected readonly formatGel = formatGel;

  constructor() {
    void this.load();
  }

  protected date(value: string): string {
    return formatLocalDate(value, this.transloco.getActiveLang());
  }

  protected time(value: string): string {
    return formatLocalTime(value);
  }

  private async load(): Promise<void> {
    try {
      this.trip.set(await this.api.trip(this.tripId));
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }
}
