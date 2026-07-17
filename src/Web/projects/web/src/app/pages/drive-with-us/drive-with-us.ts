import { Component, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { DriverApplicationRequest, LeadsApi } from '../../leads/leads-api';
import { SeoService } from '../../seo.service';
import { TURNSTILE_ACTIONS } from '../../shared/turnstile/turnstile-api';
import { Turnstile } from '../../shared/turnstile/turnstile';

@Component({
  selector: 'app-drive-with-us',
  imports: [ReactiveFormsModule, RouterLink, Turnstile, TranslocoPipe],
  templateUrl: './drive-with-us.html',
})
export class DriveWithUsPage {
  private readonly api = inject(LeadsApi);
  private readonly transloco = inject(TranslocoService);
  private readonly turnstile = viewChild(Turnstile);

  protected readonly working = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected readonly turnstileAction = TURNSTILE_ACTIONS.driverApplicationSubmit;
  protected turnstileToken = '';

  protected readonly form = inject(NonNullableFormBuilder).group({
    name: ['', Validators.required],
    email: ['', [Validators.required, Validators.email]],
    phone: ['', Validators.required],
    city: ['', Validators.required],
    vehicleDesc: ['', Validators.required],
    languages: ['', Validators.required],
  });

  constructor() {
    inject(SeoService).apply({
      titleKey: 'driveWithUs.metaTitle',
      descriptionKey: 'driveWithUs.metaDescription',
      path: 'drive-with-us',
    });
  }

  protected async submit(): Promise<void> {
    if (this.working() || !this.turnstileToken) return;
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.working.set(true);
    this.error.set(null);
    try {
      await this.api.submitDriverApplication(this.buildRequest());
      this.submitted.set(true);
    } catch {
      this.error.set(this.transloco.translate('driveWithUs.submitError'));
      this.turnstileToken = '';
      this.turnstile()?.reset();
    } finally {
      this.working.set(false);
    }
  }

  protected turnstileUnavailable(): void {
    this.turnstileToken = '';
    this.error.set(this.transloco.translate('driveWithUs.verificationUnavailable'));
  }

  private buildRequest(): DriverApplicationRequest {
    const value = this.form.getRawValue();
    return {
      name: value.name.trim(),
      email: value.email.trim(),
      phone: value.phone.trim(),
      city: value.city.trim(),
      vehicleDesc: value.vehicleDesc.trim(),
      languages: value.languages.trim(),
      turnstileToken: this.turnstileToken,
    };
  }
}
