import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AuditEntry, AuditList } from '../../core/api-types';
import { AuditApi } from '../../core/audit-api';
import { problemMessage } from '../../core/format';

const ENTITIES = [
  'Place',
  'PlaceDriveTime',
  'RouteProduct',
  'RouteStop',
  'AddOn',
  'PriceMatrixEntry',
  'Driver',
  'Vehicle',
  'DriverDocument',
  'DriverApplication',
  'DriverAvailabilityBlock',
  'Payout',
];

@Component({
  selector: 'app-audit',
  imports: [DatePipe, FormsModule, TranslocoPipe],
  templateUrl: './audit.html',
})
export class AuditPage {
  private readonly api = inject(AuditApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly entities = ENTITIES;
  protected readonly actions = ['Created', 'Updated', 'Deleted'];

  protected entity = '';
  protected action = '';
  protected from = '';
  protected to = '';

  protected readonly result = signal<AuditList | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly page = signal(1);
  protected readonly expandedId = signal<number | null>(null);

  protected readonly totalPages = computed(() => {
    const result = this.result();
    return result ? Math.max(1, Math.ceil(result.total / result.pageSize)) : 1;
  });

  constructor() {
    void this.load();
  }

  protected async applyFilters(): Promise<void> {
    this.page.set(1);
    await this.load();
  }

  protected async goToPage(page: number): Promise<void> {
    this.page.set(page);
    await this.load();
  }

  protected toggleDiff(entry: AuditEntry): void {
    this.expandedId.update((current) => (current === entry.id ? null : entry.id));
  }

  protected prettyDiff(entry: AuditEntry): string {
    try {
      return JSON.stringify(JSON.parse(entry.diffJson), null, 2);
    } catch {
      return entry.diffJson;
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.result.set(await this.api.list({
        entity: this.entity || undefined,
        action: this.action || undefined,
        fromUtc: this.from ? new Date(this.from).toISOString() : undefined,
        toUtc: this.to ? new Date(this.to).toISOString() : undefined,
        page: this.page(),
        pageSize: 50,
      }));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
