import { Component, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { CustomTripRequest, LeadsApi } from '../../leads/leads-api';
import { SeoService } from '../../seo.service';
import { TURNSTILE_ACTIONS } from '../../shared/turnstile/turnstile-api';
import { Turnstile } from '../../shared/turnstile/turnstile';

@Component({
  selector: 'app-custom-trip',
  imports: [ReactiveFormsModule, RouterLink, Turnstile, TranslocoPipe],
  templateUrl: './custom-trip.html',
})
export class CustomTripPage {
  private readonly api = inject(LeadsApi);
  private readonly transloco = inject(TranslocoService);
  private readonly turnstile = viewChild(Turnstile);

  protected readonly working = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected readonly turnstileAction = TURNSTILE_ACTIONS.customTripSubmit;
  protected turnstileToken = '';

  protected readonly form = inject(NonNullableFormBuilder).group({
    name: ['', Validators.required],
    email: ['', [Validators.required, Validators.email]],
    phone: ['', Validators.required],
    description: ['', Validators.required],
    dateFrom: [''],
    dateTo: [''],
    pax: [''],
    budgetGel: [''],
  });

  constructor() {
    inject(SeoService).apply({
      titleKey: 'customTrip.metaTitle',
      descriptionKey: 'customTrip.metaDescription',
      path: 'custom-trip',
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
      await this.api.submitCustomTrip(this.buildRequest());
      this.submitted.set(true);
    } catch {
      this.error.set(this.transloco.translate('customTrip.submitError'));
      this.turnstileToken = '';
      this.turnstile()?.reset();
    } finally {
      this.working.set(false);
    }
  }

  protected turnstileUnavailable(): void {
    this.turnstileToken = '';
    this.error.set(this.transloco.translate('customTrip.verificationUnavailable'));
  }

  private buildRequest(): CustomTripRequest {
    const value = this.form.getRawValue();
    return {
      name: value.name.trim(),
      email: value.email.trim(),
      phone: value.phone.trim(),
      description: value.description.trim(),
      dateFrom: value.dateFrom || null,
      dateTo: value.dateTo || null,
      pax: value.pax ? Number(value.pax) : null,
      // The form collects whole GEL; the API stores integer tetri.
      budgetTetri: value.budgetGel ? Math.round(Number(value.budgetGel) * 100) : null,
      turnstileToken: this.turnstileToken,
    };
  }
}
