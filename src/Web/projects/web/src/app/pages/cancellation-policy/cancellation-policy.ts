import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { CancellationPolicy } from '../../booking/booking-api';
import { ContentPage } from '../../content/content-api';
import { markNotFound } from '../../core/not-found-response';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

/** One row of the refund table, built from the published tiers. */
interface RefundTier {
  noticeKey: string;
  noticeParams: Record<string, number>;
  refundKey: string;
  refundParams: Record<string, number>;
}

/**
 * The cancellation policy: authored prose with a refund table generated from
 * the tiers the API publishes.
 *
 * The numbers are deliberately not authored. They are configuration the refund
 * calculator reads, so a hand-written table would state a refund the platform
 * might not pay the moment that configuration changed.
 */
@Component({
  selector: 'app-cancellation-policy',
  imports: [RouterLink, SiteFooter, SiteHeader, TranslocoPipe],
  templateUrl: './cancellation-policy.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CancellationPolicyPage {
  private readonly snapshot = inject(ActivatedRoute).snapshot;
  protected readonly page: ContentPage | null = this.snapshot.data['page'] ?? null;
  protected readonly policy: CancellationPolicy | null = this.snapshot.data['policy'] ?? null;
  protected readonly tiers: RefundTier[] = this.policy ? buildTiers(this.policy) : [];
  protected readonly homePath = `/${DEFAULT_LOCALE}`;

  constructor() {
    const seo = inject(SeoService);
    if (!this.page) {
      seo.apply({
        titleKey: 'notFound.title',
        descriptionKey: 'notFound.body',
        path: '',
        robots: 'noindex,follow',
      });
      markNotFound();
      return;
    }

    seo.apply({
      title: this.page.seoTitle ?? this.page.title,
      description: this.page.seoDescription ?? '',
      path: 'cancellation-policy',
    });
  }
}

/**
 * Describes the tiers in the order a reader meets them, from the most notice to
 * the least. Each boundary is stated once: the full-refund tier runs from its
 * threshold upwards, the partial tier from its own threshold up to the full one,
 * and the last tier covers everything below.
 */
function buildTiers(policy: CancellationPolicy): RefundTier[] {
  return [
    {
      noticeKey: 'cancellationPolicy.noticeAtLeast',
      noticeParams: { hours: policy.fullRefundHours },
      refundKey: 'cancellationPolicy.refundFull',
      refundParams: {},
    },
    {
      noticeKey: 'cancellationPolicy.noticeBetween',
      noticeParams: { from: policy.partialRefundHours, to: policy.fullRefundHours },
      refundKey: 'cancellationPolicy.refundPartial',
      refundParams: { pct: policy.partialRefundPct },
    },
    {
      noticeKey: 'cancellationPolicy.noticeUnder',
      noticeParams: { hours: policy.partialRefundHours },
      refundKey: 'cancellationPolicy.refundNone',
      refundParams: {},
    },
  ];
}
