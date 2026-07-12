import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { VehicleClass } from '../../core/api-types';
import { CatalogApi } from '../../core/catalog-api';
import { formatGel, parseGelToTetri, problemMessage } from '../../core/format';

interface MatrixRow {
  routeId: number;
  routeSlug: string;
  titleEn: string;
  published: boolean;
  /** GEL text per vehicle class id; empty = no price for that class. */
  cells: Record<number, string>;
}

@Component({
  selector: 'app-price-matrix',
  imports: [FormsModule, RouterLink, TranslocoPipe],
  templateUrl: './price-matrix.html',
})
export class PriceMatrixPage {
  private readonly api = inject(CatalogApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly vehicleClasses = signal<VehicleClass[]>([]);
  protected readonly rows = signal<MatrixRow[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly savingRouteId = signal<number | null>(null);

  constructor() {
    void this.load();
  }

  protected async saveRow(row: MatrixRow): Promise<void> {
    const prices: { vehicleClassId: number; priceTetri: number }[] = [];
    for (const vehicleClass of this.vehicleClasses()) {
      const cell = (row.cells[vehicleClass.id] ?? '').trim();
      if (cell.length === 0) {
        continue;
      }
      const tetri = parseGelToTetri(cell);
      if (tetri === null || tetri <= 0) {
        this.error.set(this.transloco.translate('prices.badCell', {
          route: row.titleEn,
          class: vehicleClass.code,
        }));
        return;
      }
      prices.push({ vehicleClassId: vehicleClass.id, priceTetri: tetri });
    }

    this.savingRouteId.set(row.routeId);
    this.error.set(null);
    this.notice.set(null);
    try {
      await this.api.replacePrices(row.routeId, prices);
      this.notice.set(this.transloco.translate('common.saved'));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.savingRouteId.set(null);
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      const matrix = await this.api.getPriceMatrix();
      this.vehicleClasses.set(matrix.vehicleClasses);
      this.rows.set(matrix.rows.map((row) => {
        const cells: Record<number, string> = {};
        for (const vehicleClass of matrix.vehicleClasses) {
          const entry = row.prices.find((p) => p.vehicleClassId === vehicleClass.id);
          cells[vehicleClass.id] = entry ? formatGel(entry.priceTetri) : '';
        }
        return {
          routeId: row.routeId,
          routeSlug: row.routeSlug,
          titleEn: row.titleEn,
          published: row.published,
          cells,
        };
      }));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
