import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { RouteSummary } from '../../catalog/catalog-api';
import { routeTypeKey } from '../../catalog/route-format';
import { DisplayCurrency } from '../../core/display-currency';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

const FEATURED_LIMIT = 4;

/**
 * Themed shortcuts into the route list. Each `tag` is matched against the place
 * catalog's tag vocabulary, so these values must exist in the imported places
 * for the link to return anything.
 * TODO(lasha): confirm these tag values against data/seeds/places.csv.
 */
const NICHE_ENTRY_POINTS: readonly { tag: string; titleKey: string; bodyKey: string }[] = [
  { tag: 'wine', titleKey: 'home.niche.wineTitle', bodyKey: 'home.niche.wineBody' },
  { tag: 'mountains', titleKey: 'home.niche.mountainsTitle', bodyKey: 'home.niche.mountainsBody' },
  { tag: 'orthodox', titleKey: 'home.niche.orthodoxTitle', bodyKey: 'home.niche.orthodoxBody' },
];

@Component({
  selector: 'app-home',
  imports: [RouterLink, TranslocoPipe, SiteFooter, SiteHeader],
  templateUrl: './home.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class HomePage {
  protected readonly currency = inject(DisplayCurrency);
  protected readonly featured: RouteSummary[] = (
    (inject(ActivatedRoute).snapshot.data['routes'] as RouteSummary[] | undefined) ?? []
  ).slice(0, FEATURED_LIMIT);
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;
  protected readonly bookPath = `/${DEFAULT_LOCALE}/book`;
  protected readonly niches = NICHE_ENTRY_POINTS;

  constructor() {
    inject(SeoService).apply({
      titleKey: 'home.metaTitle',
      descriptionKey: 'home.metaDescription',
      path: '',
    });
  }

  protected detailPath(slug: string): string {
    return `/${DEFAULT_LOCALE}/routes/${slug}`;
  }

  protected typeKey(route: RouteSummary): string {
    return routeTypeKey(route.type);
  }
}
