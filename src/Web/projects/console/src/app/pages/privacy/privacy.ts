import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { ComplianceApi, TravelerErasureResult } from '../../core/compliance-api';

type ErasureError = 'active' | 'protected' | 'notFound' | 'failed';

@Component({
  selector: 'app-privacy',
  imports: [ReactiveFormsModule, TranslocoPipe],
  templateUrl: './privacy.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PrivacyPage {
  private readonly api = inject(ComplianceApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
  });
  protected readonly submitting = signal(false);
  protected readonly error = signal<ErasureError | null>(null);
  protected readonly result = signal<TravelerErasureResult | null>(null);

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    const { email } = this.form.getRawValue();
    if (!confirm(this.transloco.translate('privacy.confirm', { email }))) return;

    this.submitting.set(true);
    this.error.set(null);
    this.result.set(null);
    try {
      this.result.set(await this.api.eraseTraveler(email));
      this.form.reset();
    } catch (error) {
      this.error.set(this.mapError(error));
    } finally {
      this.submitting.set(false);
    }
  }

  private mapError(error: unknown): ErasureError {
    if (!(error instanceof HttpErrorResponse)) return 'failed';
    if (error.status === 404) return 'notFound';
    if (error.status === 409) {
      return error.error?.title === 'This account cannot use traveler erasure.'
        ? 'protected'
        : 'active';
    }
    return 'failed';
  }
}
