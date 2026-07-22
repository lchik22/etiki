import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminReview, ReviewsApi } from '../../core/reviews-api';

@Component({
  selector: 'app-reviews',
  imports: [DatePipe, TranslocoPipe],
  templateUrl: './reviews.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReviewsPage {
  private readonly api = inject(ReviewsApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly reviews = signal<AdminReview[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal(false);
  protected readonly working = signal<number | null>(null);

  constructor() {
    void this.load();
  }

  protected async approve(review: AdminReview): Promise<void> {
    await this.run(review.id, () => this.api.approve(review.id));
  }

  protected async reject(review: AdminReview): Promise<void> {
    const reason = prompt(this.transloco.translate('reviews.rejectPrompt'))?.trim();
    if (!reason) return;
    await this.run(review.id, () => this.api.reject(review.id, reason));
  }

  protected stars(rating: number): string {
    return '★'.repeat(rating);
  }

  private async run(id: number, action: () => Promise<void>): Promise<void> {
    if (this.working() !== null) return;
    this.working.set(id);
    this.error.set(false);
    try {
      await action();
      this.reviews.update((reviews) => reviews.filter((review) => review.id !== id));
    } catch {
      this.error.set(true);
    } finally {
      this.working.set(null);
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(false);
    try {
      this.reviews.set(await this.api.list('pending'));
    } catch {
      this.error.set(true);
    } finally {
      this.loading.set(false);
    }
  }
}
