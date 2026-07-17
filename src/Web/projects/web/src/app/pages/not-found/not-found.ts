import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { markNotFound } from '../../core/not-found-response';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-not-found',
  imports: [RouterLink, SiteFooter, SiteHeader, TranslocoPipe],
  templateUrl: './not-found.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NotFoundPage {
  protected readonly homePath = `/${DEFAULT_LOCALE}`;
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;
  protected readonly guidesPath = `/${DEFAULT_LOCALE}/guides`;
  protected readonly customTripPath = `/${DEFAULT_LOCALE}/custom-trip`;

  constructor() {
    inject(SeoService).apply({
      titleKey: 'notFound.title',
      descriptionKey: 'notFound.body',
      path: '',
      robots: 'noindex,follow',
    });
    markNotFound();
  }
}
