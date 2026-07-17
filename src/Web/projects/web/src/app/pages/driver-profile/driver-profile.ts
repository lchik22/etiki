import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { PublicDriver } from '../../catalog/catalog-api';
import { mediaSrcset, mediaVariantUrl } from '../../core/media-url';
import { markNotFound } from '../../core/not-found-response';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-driver-profile',
  imports: [RouterLink, TranslocoPipe, SiteFooter, SiteHeader],
  templateUrl: './driver-profile.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DriverProfilePage {
  protected readonly driver: PublicDriver | null =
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
}
