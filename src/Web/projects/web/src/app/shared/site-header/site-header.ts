import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { DEFAULT_LOCALE } from '../../locales';
import { CurrencySelector } from '../currency-selector/currency-selector';

/** Site-wide navigation for the public marketing pages. */
@Component({
  selector: 'app-site-header',
  imports: [RouterLink, TranslocoPipe, CurrencySelector],
  templateUrl: './site-header.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SiteHeader {
  protected readonly homePath = `/${DEFAULT_LOCALE}`;
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;
  protected readonly driversPath = `/${DEFAULT_LOCALE}/drivers`;
  protected readonly guidesPath = `/${DEFAULT_LOCALE}/guides`;
  protected readonly customTripPath = `/${DEFAULT_LOCALE}/custom-trip`;
  protected readonly driveWithUsPath = `/${DEFAULT_LOCALE}/drive-with-us`;
  protected readonly bookPath = `/${DEFAULT_LOCALE}/book`;
}
