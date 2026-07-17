import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { PublicDriver } from '../../catalog/catalog-api';
import { mediaSrcset, mediaVariantUrl } from '../../core/media-url';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-drivers',
  imports: [RouterLink, TranslocoPipe, SiteFooter, SiteHeader],
  templateUrl: './drivers.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DriversPage {
  protected readonly drivers: PublicDriver[] =
    inject(ActivatedRoute).snapshot.data['drivers'] ?? [];

  constructor() {
    inject(SeoService).apply({
      titleKey: 'drivers.metaTitle',
      descriptionKey: 'drivers.metaDescription',
      path: 'drivers',
    });
  }

  protected profilePath(id: number): string {
    return `/${DEFAULT_LOCALE}/drivers/${id}`;
  }

  protected photoUrl(key: string): string {
    return mediaVariantUrl(key, 400);
  }

  protected photoSrcset(key: string): string | null {
    return mediaSrcset(key);
  }

  /** Distinct vehicle classes the driver can serve, for the directory card. */
  protected vehicleClasses(driver: PublicDriver): string {
    return [...new Set(driver.vehicles.map((v) => v.vehicleClassNameEn))].join(', ');
  }
}
