import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { DriverConsoleApi, DriverEarnings } from '../../core/driver-console-api';
import { formatGel, formatLocalDate } from '../../core/format';

@Component({
  selector: 'app-driver-earnings',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './driver-earnings.html',
})
export class DriverEarningsPage {
  private readonly api = inject(DriverConsoleApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly result = signal<DriverEarnings | null>(null);
  protected readonly page = signal(1);
  protected readonly loading = signal(true);
  protected readonly error = signal(false);
  protected readonly formatGel = formatGel;
  protected readonly totalPages = computed(() => {
    const result = this.result();
    return result ? Math.max(1, Math.ceil(result.total / result.pageSize)) : 1;
  });

  constructor() {
    void this.load();
  }

  protected date(value: string): string {
    return formatLocalDate(value, this.transloco.getActiveLang());
  }

  protected async goToPage(page: number): Promise<void> {
    this.page.set(page);
    await this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(false);
    try {
      this.result.set(await this.api.earnings(this.page()));
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }
}
