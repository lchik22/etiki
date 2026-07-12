import { Component, inject, signal } from '@angular/core';
import { FormsModule, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminPlace, AdminRouteDetail, VehicleClass } from '../../core/api-types';
import { CatalogApi } from '../../core/catalog-api';
import { formatGel, parseGelToTetri, problemMessage } from '../../core/format';

interface StopDraft {
  placeId: number;
  stayMinutes: number;
  noteEn: string;
}

interface PriceDraft {
  vehicleClass: VehicleClass;
  gel: string;
}

@Component({
  selector: 'app-route-detail',
  imports: [FormsModule, ReactiveFormsModule, RouterLink, TranslocoPipe],
  templateUrl: './route-detail.html',
})
export class RouteDetailPage {
  private readonly api = inject(CatalogApi);
  private readonly transloco = inject(TranslocoService);
  private readonly routeId = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly route = signal<AdminRouteDetail | null>(null);
  protected readonly places = signal<AdminPlace[]>([]);
  protected readonly stops = signal<StopDraft[]>([]);
  protected readonly prices = signal<PriceDraft[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly saving = signal(false);

  protected readonly form = inject(NonNullableFormBuilder).group({
    slug: ['', Validators.required],
    titleEn: ['', Validators.required],
    summaryEn: ['', Validators.required],
    type: ['day_trip', Validators.required],
    durationHours: ['', Validators.required],
    activeMonthFrom: [''],
    activeMonthTo: [''],
    departurePlaceId: ['', Validators.required],
    published: [false],
  });

  constructor() {
    void this.load();
  }

  protected async saveDetails(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    await this.run(async () => {
      const updated = await this.api.updateRoute(this.routeId, {
        slug: value.slug.trim(),
        titleEn: value.titleEn.trim(),
        summaryEn: value.summaryEn.trim(),
        type: value.type,
        durationHours: Number(value.durationHours),
        activeMonthFrom: value.activeMonthFrom.trim().length > 0 ? Number(value.activeMonthFrom) : null,
        activeMonthTo: value.activeMonthTo.trim().length > 0 ? Number(value.activeMonthTo) : null,
        departurePlaceId: Number(value.departurePlaceId),
        published: value.published,
      });
      this.apply(updated);
    });
  }

  protected addStop(): void {
    const firstPlace = this.places()[0];
    if (!firstPlace) {
      return;
    }
    this.stops.update((stops) => [...stops, { placeId: firstPlace.id, stayMinutes: 30, noteEn: '' }]);
  }

  protected removeStop(index: number): void {
    this.stops.update((stops) => stops.filter((_, i) => i !== index));
  }

  protected moveStop(index: number, delta: -1 | 1): void {
    this.stops.update((stops) => {
      const target = index + delta;
      if (target < 0 || target >= stops.length) {
        return stops;
      }
      const next = [...stops];
      [next[index], next[target]] = [next[target], next[index]];
      return next;
    });
  }

  protected async saveStops(): Promise<void> {
    await this.run(async () => {
      const updated = await this.api.replaceStops(
        this.routeId,
        this.stops().map((stop) => ({
          placeId: Number(stop.placeId),
          stayMinutes: Number(stop.stayMinutes),
          noteEn: stop.noteEn.trim().length > 0 ? stop.noteEn.trim() : null,
        })),
      );
      this.apply(updated);
    });
  }

  protected async savePrices(): Promise<void> {
    const entries: { vehicleClassId: number; priceTetri: number }[] = [];
    for (const draft of this.prices()) {
      if (draft.gel.trim().length === 0) {
        continue; // an empty cell removes the price for that class
      }
      const tetri = parseGelToTetri(draft.gel);
      if (tetri === null || tetri <= 0) {
        this.error.set(
          this.transloco.translate('routeDetail.badPrice', { class: draft.vehicleClass.code }),
        );
        return;
      }
      entries.push({ vehicleClassId: draft.vehicleClass.id, priceTetri: tetri });
    }

    await this.run(async () => {
      const updated = await this.api.replacePrices(this.routeId, entries);
      this.apply(updated);
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.saving()) {
      return;
    }
    this.saving.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      await action();
      this.notice.set(this.transloco.translate('common.saved'));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      const [route, places, classes] = await Promise.all([
        this.api.getRoute(this.routeId),
        this.api.listPlaces(),
        this.api.listVehicleClasses(),
      ]);
      this.places.set(places);
      this.apply(route, classes);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    }
  }

  private apply(route: AdminRouteDetail, classes?: VehicleClass[]): void {
    this.route.set(route);
    this.form.setValue({
      slug: route.slug,
      titleEn: route.titleEn,
      summaryEn: route.summaryEn,
      type: route.type,
      durationHours: route.durationHours.toString(),
      activeMonthFrom: route.activeMonthFrom?.toString() ?? '',
      activeMonthTo: route.activeMonthTo?.toString() ?? '',
      departurePlaceId: route.departurePlaceId.toString(),
      published: route.published,
    });
    this.stops.set(route.stops.map((stop) => ({
      placeId: stop.placeId,
      stayMinutes: stop.stayMinutes,
      noteEn: stop.noteEn ?? '',
    })));

    const vehicleClasses = classes ?? this.prices().map((p) => p.vehicleClass);
    this.prices.set(vehicleClasses.map((vehicleClass) => {
      const entry = route.prices.find((p) => p.vehicleClassId === vehicleClass.id);
      return { vehicleClass, gel: entry ? formatGel(entry.priceTetri) : '' };
    }));
  }
}
