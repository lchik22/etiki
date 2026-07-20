import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { RouteSummary, RouteType } from '../../catalog/catalog-api';
import { routeTypeKey, seasonMonths } from '../../catalog/route-format';
import { DisplayCurrency } from '../../core/display-currency';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-routes',
  imports: [RouterLink, TranslocoPipe, SiteFooter, SiteHeader],
  templateUrl: './routes.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoutesPage {
  protected readonly currency = inject(DisplayCurrency);
  protected readonly routes = signal<RouteSummary[]>([]);
  protected readonly activeTag = signal<string | null>(null);
  protected readonly routesPath = `/${DEFAULT_LOCALE}/routes`;

  constructor() {
    const activatedRoute = inject(ActivatedRoute);

    // Track the route reactively rather than reading the snapshot once: choosing
    // a theme only changes the query string, which reuses this component instead
    // of recreating it. Both streams emit synchronously on subscribe, so server
    // rendering still serialises a populated list.
    const subscriptions = [
      activatedRoute.data.subscribe((data) =>
        this.routes.set((data['routes'] as RouteSummary[]) ?? []),
      ),
      activatedRoute.queryParamMap.subscribe((params) => this.activeTag.set(params.get('tag'))),
    ];
    inject(DestroyRef).onDestroy(() => subscriptions.forEach((s) => s.unsubscribe()));

    inject(SeoService).apply({
      titleKey: 'routes.metaTitle',
      descriptionKey: 'routes.metaDescription',
      // Themed views are filtered slices of the same list, so they canonicalise
      // to the unfiltered page rather than competing with it.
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
