import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';
import { TURNSTILE_ACTIONS } from '../../shared/turnstile/turnstile-api';
import { Turnstile } from '../../shared/turnstile/turnstile';
import { environment } from '../../../environments/environment';

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, Turnstile],
  templateUrl: './register.html',
})
export class RegisterPage {
  private readonly auth = inject(AuthService);
  private readonly turnstile = viewChild(Turnstile);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required, Validators.minLength(8)]],
    acceptedTermsAndPrivacy: [false, Validators.requiredTrue],
  });

  protected readonly submitting = signal(false);
  protected readonly error = signal<'invalid' | 'failed' | 'verification' | null>(null);
  protected readonly registeredEmail = signal<string | null>(null);
  protected readonly turnstileAction = TURNSTILE_ACTIONS.authRegister;
  protected readonly termsUrl = `${environment.publicBaseUrl}/en/terms`;
  protected readonly privacyUrl = `${environment.publicBaseUrl}/en/privacy`;
  protected turnstileToken = '';

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || !this.turnstileToken || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    const { email, password, acceptedTermsAndPrivacy } = this.form.getRawValue();
    try {
      await this.auth.register(email, password, acceptedTermsAndPrivacy, this.turnstileToken);
      this.registeredEmail.set(email);
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 400 ? 'invalid' : 'failed',
      );
    } finally {
      this.submitting.set(false);
      this.turnstileToken = '';
      this.turnstile()?.reset();
    }
  }

  protected turnstileUnavailable(): void {
    this.turnstileToken = '';
    this.error.set('verification');
  }
}
