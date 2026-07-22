import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { PublicDriverDetail } from '../../catalog/catalog-api';
import { mediaSrcset, mediaVariantUrl } from '../../core/media-url';
import { markNotFound } from '../../core/not-found-response';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { aggregateRatingJsonLd } from '../../reviews/review-jsonld';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-driver-profile',
  imports: [DatePipe, RouterLink, TranslocoPipe, SiteFooter, SiteHeader],
  templateUrl: './driver-profile.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DriverProfilePage {
  protected readonly driver: PublicDriverDetail | null =
    inject(ActivatedRoute).snapshot.data['driver'] ?? null;
  protected readonly driversPath = `/${DEFAULT_LOCALE}/drivers`;
  protected readonly bookPath = `/${DEFAULT_LOCALE}/book`;

  constructor() {
    const seo = inject(SeoService);
    const transloco = inject(TranslocoService);
    if (this.driver) {
      seo.apply({
        title: `${this.driver.displayName} — ETIKI`,
        description:
          this.driver.bioEn ??
          transloco.translate('driverProfile.metaFallback', { name: this.driver.displayName }),
        path: `drivers/${this.driver.id}`,
        ...(this.driver.photo ? { image: mediaVariantUrl(this.driver.photo, 800) } : {}),
      });
      const aggregateRating = aggregateRatingJsonLd(this.driver.reviewSummary);
      seo.setJsonLd({
        '@context': 'https://schema.org',
        '@type': 'Person',
        name: this.driver.displayName,
        url: seo.absoluteUrlFor(`drivers/${this.driver.id}`),
        ...(this.driver.photo ? { image: mediaVariantUrl(this.driver.photo, 800) } : {}),
        ...(aggregateRating ? { aggregateRating } : {}),
      });
    } else {
      seo.apply({
        titleKey: 'driverProfile.notFoundTitle',
        descriptionKey: 'driverProfile.notFoundBody',
        path: 'drivers',
        robots: 'noindex,nofollow',
      });
      markNotFound();
    }
  }

  protected photoUrl(key: string): string {
    return mediaVariantUrl(key, 400);
  }

  protected photoSrcset(key: string): string | null {
    return mediaSrcset(key);
  }

  protected stars(rating: number): string {
    return '★'.repeat(rating);
  }
}
