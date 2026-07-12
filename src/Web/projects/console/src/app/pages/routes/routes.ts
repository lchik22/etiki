import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminPlace, AdminRouteSummary } from '../../core/api-types';
import { CatalogApi } from '../../core/catalog-api';
import { problemMessage } from '../../core/format';

@Component({
  selector: 'app-routes',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe],
  templateUrl: './routes.html',
})
export class RoutesPage {
  private readonly api = inject(CatalogApi);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);

  protected readonly routes = signal<AdminRouteSummary[]>([]);
  protected readonly places = signal<AdminPlace[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly creating = signal(false);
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

  protected startCreate(): void {
    this.form.reset({ type: 'day_trip', published: false });
    this.creating.set(true);
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }

    this.saving.set(true);
    this.error.set(null);
    try {
      const value = this.form.getRawValue();
      const created = await this.api.createRoute({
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
      this.creating.set(false);
      await this.router.navigate(['/routes', created.id]);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  protected async remove(route: AdminRouteSummary): Promise<void> {
    if (!confirm(this.transloco.translate('common.confirmDelete', { name: route.titleEn }))) {
      return;
    }

    this.error.set(null);
    try {
      await this.api.deleteRoute(route.id);
      await this.load();
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      const [routes, places] = await Promise.all([this.api.listRoutes(), this.api.listPlaces()]);
      this.routes.set(routes);
      this.places.set(places);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
