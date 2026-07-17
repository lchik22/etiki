import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { emailAddress, emailLink, whatsAppLink } from '../../core/contact';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-about',
  imports: [RouterLink, SiteFooter, SiteHeader, TranslocoPipe],
  templateUrl: './about.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AboutPage {
  protected readonly driversPath = `/${DEFAULT_LOCALE}/drivers`;
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;
  protected readonly customTripPath = `/${DEFAULT_LOCALE}/custom-trip`;

  protected readonly whatsAppUrl = whatsAppLink();
  protected readonly emailUrl = emailLink();
  protected readonly emailText = emailAddress();

  constructor() {
    inject(SeoService).apply({
      titleKey: 'about.metaTitle',
      descriptionKey: 'about.metaDescription',
      path: 'about',
    });
  }
}
