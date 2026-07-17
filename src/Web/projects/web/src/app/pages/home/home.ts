import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { RouteSummary } from '../../catalog/catalog-api';
import { routeTypeKey } from '../../catalog/route-format';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteHeader } from '../../shared/site-header/site-header';

const FEATURED_LIMIT = 4;

@Component({
  selector: 'app-home',
  imports: [RouterLink, TranslocoPipe, SiteHeader],
  templateUrl: './home.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class HomePage {
  protected readonly featured: RouteSummary[] = (
    (inject(ActivatedRoute).snapshot.data['routes'] as RouteSummary[] | undefined) ?? []
  ).slice(0, FEATURED_LIMIT);
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;
  protected readonly bookPath = `/${DEFAULT_LOCALE}/book`;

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
