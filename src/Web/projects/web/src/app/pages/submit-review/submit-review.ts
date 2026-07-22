import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { DEFAULT_LOCALE } from '../../locales';
import { ReviewsApi } from '../../reviews/reviews-api';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

type SubmitState = 'ready' | 'invalid' | 'used' | 'success';

@Component({
  selector: 'app-submit-review',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, SiteFooter, SiteHeader],
  templateUrl: './submit-review.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SubmitReviewPage {
  private readonly api = inject(ReviewsApi);
  private readonly token = this.readToken(inject(ActivatedRoute).snapshot.fragment);

  protected readonly homePath = `/${DEFAULT_LOCALE}`;
  protected readonly state = signal<SubmitState>(this.token ? 'ready' : 'invalid');
  protected readonly submitting = signal(false);
  protected readonly failed = signal(false);
  protected readonly ratings = [5, 4, 3, 2, 1];
  protected readonly form = inject(NonNullableFormBuilder).group({
    rating: [0, [Validators.required, Validators.min(1), Validators.max(5)]],
    text: ['', [Validators.required, Validators.maxLength(2000)]],
  });

  constructor() {
    inject(SeoService).apply({
      titleKey: 'reviewSubmit.metaTitle',
      descriptionKey: 'reviewSubmit.metaDescription',
      path: 'reviews/submit',
      robots: 'noindex,nofollow',
    });
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    if (!this.token || this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.failed.set(false);
    try {
      const value = this.form.getRawValue();
      await this.api.submit({
        token: this.token,
        rating: value.rating,
        text: value.text.trim(),
      });
      this.state.set('success');
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 409) {
        this.state.set('used');
      } else if (error instanceof HttpErrorResponse && error.status === 400) {
        this.state.set('invalid');
      } else {
        this.failed.set(true);
      }
    } finally {
      this.submitting.set(false);
    }
  }

  private readToken(fragment: string | null): string {
    const token = new URLSearchParams(fragment ?? '').get('token')?.trim();
    return token ?? '';
  }
}
