import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminPlace, SavePlace } from '../../core/api-types';
import { CatalogApi } from '../../core/catalog-api';
import { parseList, problemMessage } from '../../core/format';
import { MediaApi } from '../../core/media-api';

@Component({
  selector: 'app-places',
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './places.html',
})
export class PlacesPage {
  private readonly api = inject(CatalogApi);
  private readonly media = inject(MediaApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly places = signal<AdminPlace[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  /** null = closed, 0 = creating, otherwise the id being edited. */
  protected readonly editingId = signal<number | null>(null);
  protected readonly saving = signal(false);
  protected readonly uploading = signal(false);

  protected readonly form = inject(NonNullableFormBuilder).group({
    slug: ['', Validators.required],
    nameEn: ['', Validators.required],
    region: ['', Validators.required],
    lat: [''],
    lng: [''],
    tags: [''],
    openMonthFrom: [''],
    openMonthTo: [''],
    hoursNote: [''],
    fourWdRequired: [false],
    descriptionEn: [''],
    photos: [''],
  });

  constructor() {
    void this.load();
  }

  protected startCreate(): void {
    this.form.reset();
    this.editingId.set(0);
  }

  protected startEdit(place: AdminPlace): void {
    this.form.setValue({
      slug: place.slug,
      nameEn: place.nameEn,
      region: place.region,
      lat: place.lat?.toString() ?? '',
      lng: place.lng?.toString() ?? '',
      tags: place.tags.join(', '),
      openMonthFrom: place.openMonthFrom?.toString() ?? '',
      openMonthTo: place.openMonthTo?.toString() ?? '',
      hoursNote: place.hoursNote ?? '',
      fourWdRequired: place.fourWdRequired,
      descriptionEn: place.descriptionEn ?? '',
      photos: place.photos.join(', '),
    });
    this.editingId.set(place.id);
  }

  protected cancel(): void {
    this.editingId.set(null);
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
      const id = this.editingId();
      const place = this.toRequest();
      if (id === 0) {
        await this.api.createPlace(place);
      } else if (id !== null) {
        await this.api.updatePlace(id, place);
      }
      this.editingId.set(null);
      await this.load();
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  protected async remove(place: AdminPlace): Promise<void> {
    if (!confirm(this.transloco.translate('common.confirmDelete', { name: place.nameEn }))) {
      return;
    }

    this.error.set(null);
    try {
      await this.api.deletePlace(place.id);
      await this.load();
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    }
  }

  protected async uploadPhoto(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file || this.uploading()) {
      return;
    }

    this.uploading.set(true);
    this.error.set(null);
    try {
      const uploaded = await this.media.uploadImage(file);
      const current = this.form.controls.photos.value;
      this.form.controls.photos.setValue(
        current.trim().length > 0 ? `${current}, ${uploaded.originalKey}` : uploaded.originalKey,
      );
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.uploading.set(false);
      input.value = '';
    }
  }

  private toRequest(): SavePlace {
    const value = this.form.getRawValue();
    return {
      slug: value.slug.trim(),
      nameEn: value.nameEn.trim(),
      region: value.region.trim(),
      lat: value.lat.trim().length > 0 ? Number(value.lat) : null,
      lng: value.lng.trim().length > 0 ? Number(value.lng) : null,
      tags: parseList(value.tags),
      openMonthFrom: value.openMonthFrom.trim().length > 0 ? Number(value.openMonthFrom) : null,
      openMonthTo: value.openMonthTo.trim().length > 0 ? Number(value.openMonthTo) : null,
      hoursNote: value.hoursNote.trim().length > 0 ? value.hoursNote.trim() : null,
      fourWdRequired: value.fourWdRequired,
      descriptionEn: value.descriptionEn.trim().length > 0 ? value.descriptionEn.trim() : null,
      photos: parseList(value.photos),
    };
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.places.set(await this.api.listPlaces());
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
