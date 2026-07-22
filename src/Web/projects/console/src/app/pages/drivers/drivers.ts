import { Component, inject, signal } from '@angular/core';
import { FormsModule, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { DriverStatus, DriverSummary } from '../../core/api-types';
import { DriversApi } from '../../core/drivers-api';
import { parseList, problemMessage } from '../../core/format';

@Component({
  selector: 'app-drivers',
  imports: [FormsModule, ReactiveFormsModule, RouterLink, TranslocoPipe],
  templateUrl: './drivers.html',
})
export class DriversPage {
  private readonly api = inject(DriversApi);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);

  protected readonly drivers = signal<DriverSummary[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly creating = signal(false);
  protected readonly saving = signal(false);
  protected statusFilter: '' | DriverStatus = '';

  protected readonly statuses: DriverStatus[] = [
    'applied', 'vetting', 'active', 'suspended', 'offboarded',
  ];

  protected readonly form = inject(NonNullableFormBuilder).group({
    displayName: ['', Validators.required],
    languages: [''],
  });

  constructor() {
    void this.load();
  }

  protected async filterChanged(): Promise<void> {
    await this.load();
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
      const created = await this.api.create({
        displayName: value.displayName.trim(),
        bioEn: null,
        languages: parseList(value.languages),
        photo: null,
        commissionPctOverride: null,
      });
      this.creating.set(false);
      await this.router.navigate(['/drivers', created.id]);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.drivers.set(await this.api.list(this.statusFilter === '' ? undefined : this.statusFilter));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
