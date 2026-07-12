import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminAddOn } from '../../core/api-types';
import { CatalogApi } from '../../core/catalog-api';
import { formatGel, parseGelToTetri, problemMessage } from '../../core/format';

@Component({
  selector: 'app-addons',
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './addons.html',
})
export class AddOnsPage {
  private readonly api = inject(CatalogApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly addOns = signal<AdminAddOn[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly editingId = signal<number | null>(null);
  protected readonly saving = signal(false);

  protected readonly form = inject(NonNullableFormBuilder).group({
    code: ['', Validators.required],
    nameEn: ['', Validators.required],
    priceGel: ['', Validators.required],
    active: [true],
  });

  protected readonly formatGel = formatGel;

  constructor() {
    void this.load();
  }

  protected startCreate(): void {
    this.form.reset({ active: true });
    this.editingId.set(0);
  }

  protected startEdit(addOn: AdminAddOn): void {
    this.form.setValue({
      code: addOn.code,
      nameEn: addOn.nameEn,
      priceGel: formatGel(addOn.priceTetri),
      active: addOn.active,
    });
    this.editingId.set(addOn.id);
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const priceTetri = parseGelToTetri(value.priceGel);
    if (priceTetri === null) {
      this.error.set(this.transloco.translate('addons.badPrice'));
      return;
    }

    this.saving.set(true);
    this.error.set(null);
    try {
      const request = {
        code: value.code.trim(),
        nameEn: value.nameEn.trim(),
        priceTetri,
        active: value.active,
      };
      const id = this.editingId();
      if (id === 0) {
        await this.api.createAddOn(request);
      } else if (id !== null) {
        await this.api.updateAddOn(id, request);
      }
      this.editingId.set(null);
      await this.load();
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  protected async remove(addOn: AdminAddOn): Promise<void> {
    if (!confirm(this.transloco.translate('common.confirmDelete', { name: addOn.nameEn }))) {
      return;
    }

    this.error.set(null);
    try {
      await this.api.deleteAddOn(addOn.id);
      await this.load();
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.addOns.set(await this.api.listAddOns());
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
