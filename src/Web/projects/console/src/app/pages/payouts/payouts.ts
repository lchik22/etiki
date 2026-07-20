import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { formatGel, formatLocalDate, problemMessage } from '../../core/format';
import { PayoutApi, PayoutList, PayoutStatus } from '../../core/payout-api';

@Component({
  selector: 'app-payouts',
  imports: [DatePipe, FormsModule, RouterLink, TranslocoPipe],
  templateUrl: './payouts.html',
})
export class PayoutsPage {
  private readonly api = inject(PayoutApi);
  private readonly transloco = inject(TranslocoService);

  protected status: 'all' | PayoutStatus = 'pending';
  protected readonly references: Record<number, string> = {};
  protected readonly result = signal<PayoutList | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly success = signal<string | null>(null);
  protected readonly settlingId = signal<number | null>(null);
  protected readonly page = signal(1);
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

  protected async applyFilter(): Promise<void> {
    this.page.set(1);
    await this.load();
  }

  protected async goToPage(page: number): Promise<void> {
    this.page.set(page);
    await this.load();
  }

  protected async markPaid(id: number): Promise<void> {
    const bankReference = this.references[id]?.trim();
    if (!bankReference) {
      return;
    }

    this.settlingId.set(id);
    this.error.set(null);
    this.success.set(null);
    try {
      await this.api.markPaid(id, bankReference);
      this.success.set(this.transloco.translate('payouts.markedPaid'));
      delete this.references[id];
      await this.load(false);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.settlingId.set(null);
    }
  }

  private async load(showSpinner = true): Promise<void> {
    if (showSpinner) {
      this.loading.set(true);
    }
    this.error.set(null);
    try {
      this.result.set(await this.api.list(this.status, this.page()));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
