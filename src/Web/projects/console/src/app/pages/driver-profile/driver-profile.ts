import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';

import { DriverConsoleApi, DriverProfile } from '../../core/driver-console-api';
import { parseList } from '../../core/format';

@Component({
  selector: 'app-driver-profile',
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './driver-profile.html',
})
export class DriverProfilePage {
  private readonly api = inject(DriverConsoleApi);

  protected readonly profile = signal<DriverProfile | null>(null);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal(false);
  protected readonly saved = signal(false);
  protected readonly form = inject(NonNullableFormBuilder).group({
    displayName: ['', [Validators.required, Validators.maxLength(128)]],
    bioEn: ['', Validators.maxLength(2048)],
    languages: [''],
  });

  constructor() {
    void this.load();
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    this.saving.set(true);
    this.error.set(false);
    this.saved.set(false);
    try {
      const profile = await this.api.updateProfile({
        displayName: value.displayName.trim(),
        bioEn: value.bioEn.trim() || null,
        languages: parseList(value.languages),
      });
      this.apply(profile);
      this.saved.set(true);
    } catch {
      this.error.set(true);
    } finally {
      this.saving.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      this.apply(await this.api.profile());
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }

  private apply(profile: DriverProfile): void {
    this.profile.set(profile);
    this.form.setValue({
      displayName: profile.displayName,
      bioEn: profile.bioEn ?? '',
      languages: profile.languages.join(', '),
    });
  }
}
