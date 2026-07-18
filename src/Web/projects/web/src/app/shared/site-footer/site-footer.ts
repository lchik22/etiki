import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { emailAddress, emailLink, whatsAppLink } from '../../core/contact';
import { DEFAULT_LOCALE } from '../../locales';

/** Site-wide footer: secondary navigation, legal pages, and contact channels. */
@Component({
  selector: 'app-site-footer',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './site-footer.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SiteFooter {
  protected readonly homePath = `/${DEFAULT_LOCALE}`;
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;
  protected readonly driversPath = `/${DEFAULT_LOCALE}/drivers`;
  protected readonly guidesPath = `/${DEFAULT_LOCALE}/guides`;
  protected readonly insurancePath = `/${DEFAULT_LOCALE}/insurance-2026`;
  protected readonly visaPath = `/${DEFAULT_LOCALE}/visa`;
  protected readonly customTripPath = `/${DEFAULT_LOCALE}/custom-trip`;
  protected readonly driveWithUsPath = `/${DEFAULT_LOCALE}/drive-with-us`;
  protected readonly aboutPath = `/${DEFAULT_LOCALE}/about`;
  // Authored content, reached by their reserved slugs.
  protected readonly termsPath = `/${DEFAULT_LOCALE}/terms`;
  protected readonly privacyPath = `/${DEFAULT_LOCALE}/privacy`;
  protected readonly cancellationPath = `/${DEFAULT_LOCALE}/cancellation-policy`;

  protected readonly whatsAppUrl = whatsAppLink();
  protected readonly emailUrl = emailLink();
  protected readonly emailText = emailAddress();
  protected readonly year = new Date().getFullYear();
}
