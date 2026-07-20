import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';
import { TURNSTILE_ACTIONS } from '../../shared/turnstile/turnstile-api';
import { Turnstile } from '../../shared/turnstile/turnstile';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, Turnstile],
  templateUrl: './login.html',
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly turnstile = viewChild(Turnstile);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  protected readonly submitting = signal(false);
  protected readonly error = signal<'invalid' | 'failed' | 'verification' | null>(null);
  protected readonly turnstileAction = TURNSTILE_ACTIONS.authLogin;
  protected turnstileToken = '';

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || !this.turnstileToken || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    const { email, password } = this.form.getRawValue();
    try {
      await this.auth.logIn(email, password, this.turnstileToken);
      const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');
      await this.router.navigateByUrl(returnUrl ?? this.auth.homeUrl());
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 401 ? 'invalid' : 'failed',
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
