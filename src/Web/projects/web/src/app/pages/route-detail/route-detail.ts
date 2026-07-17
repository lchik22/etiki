import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { RouteDetail } from '../../catalog/catalog-api';
import { MapPoint, mapPoints, routeTypeKey, seasonMonths } from '../../catalog/route-format';
import { markNotFound } from '../../core/not-found-response';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { RouteMap } from '../../shared/route-map/route-map';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-route-detail',
  imports: [RouterLink, TranslocoPipe, SiteFooter, SiteHeader, RouteMap],
  templateUrl: './route-detail.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RouteDetailPage {
  protected readonly route: RouteDetail | null =
    inject(ActivatedRoute).snapshot.data['routeDetail'] ?? null;
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;
  protected readonly bookPath = `/${DEFAULT_LOCALE}/book`;
  protected readonly typeKey = this.route ? routeTypeKey(this.route.type) : '';
  protected readonly season = this.route
    ? seasonMonths(this.route.activeMonthFrom, this.route.activeMonthTo)
    : null;
  protected readonly vehicleClasses = this.route
    ? this.route.prices.map((p) => p.vehicleClassNameEn).join(', ')
    : '';
  protected readonly points: MapPoint[] = this.route ? mapPoints(this.route) : [];

  constructor() {
    const seo = inject(SeoService);
    if (this.route) {
      seo.apply({
        title: `${this.route.titleEn} — ETIKI`,
        description: this.route.summaryEn,
        path: `routes/${this.route.slug}`,
      });
    } else {
      seo.apply({
        titleKey: 'routeDetail.notFoundTitle',
        descriptionKey: 'routeDetail.notFoundBody',
        path: 'routes',
        robots: 'noindex,nofollow',
      });
      markNotFound();
    }
  }

  protected bookQueryParams(): Record<string, string> {
    return this.route ? { route: this.route.slug } : {};
  }
}
