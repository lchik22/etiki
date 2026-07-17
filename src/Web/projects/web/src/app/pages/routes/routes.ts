import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { RouteSummary, RouteType } from '../../catalog/catalog-api';
import { routeTypeKey, seasonMonths } from '../../catalog/route-format';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-routes',
  imports: [RouterLink, TranslocoPipe, SiteHeader],
  templateUrl: './routes.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoutesPage {
  protected readonly routes: RouteSummary[] = inject(ActivatedRoute).snapshot.data['routes'] ?? [];

  constructor() {
    inject(SeoService).apply({
      titleKey: 'routes.metaTitle',
      descriptionKey: 'routes.metaDescription',
      path: 'routes',
    });
  }

  protected detailPath(slug: string): string {
    return `/${DEFAULT_LOCALE}/routes/${slug}`;
  }

  protected typeKey(type: RouteType): string {
    return routeTypeKey(type);
  }

  protected season(route: RouteSummary): string | null {
    return seasonMonths(route.activeMonthFrom, route.activeMonthTo);
  }
}
