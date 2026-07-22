import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { RouteDetail } from '../../catalog/catalog-api';
import { MapPoint, mapPoints, routeTypeKey, seasonMonths } from '../../catalog/route-format';
import { Analytics } from '../../core/analytics';
import { DisplayCurrency } from '../../core/display-currency';
import { markNotFound } from '../../core/not-found-response';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { aggregateRatingJsonLd } from '../../reviews/review-jsonld';
import { RouteMap } from '../../shared/route-map/route-map';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-route-detail',
  imports: [DatePipe, RouterLink, TranslocoPipe, SiteFooter, SiteHeader, RouteMap],
  templateUrl: './route-detail.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RouteDetailPage {
  protected readonly currency = inject(DisplayCurrency);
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
    const transloco = inject(TranslocoService);
    if (this.route) {
      seo.apply({
        title: `${this.route.titleEn} — ETIKI`,
        description: this.route.summaryEn,
        path: `routes/${this.route.slug}`,
      });
      seo.setJsonLd(this.buildJsonLd(seo, transloco));
      inject(Analytics).track('view_route', { route: this.route.slug });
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

  /**
   * The trip with its itinerary and per-class offers, the same questions and
   * answers the visible FAQ renders, and the visible breadcrumb trail.
   */
  private buildJsonLd(seo: SeoService, transloco: TranslocoService): object {
    const route = this.route!;
    const url = seo.absoluteUrlFor(`routes/${route.slug}`);
    const brand = transloco.translate('brand.name');
    const aggregateRating = aggregateRatingJsonLd(route.reviewSummary);

    const faq: [string, string][] = [
      [
        transloco.translate('routeDetail.faq.durationQ'),
        transloco.translate('routeDetail.faq.durationA', { hours: route.durationHours }),
      ],
      [
        transloco.translate('routeDetail.faq.vehiclesQ'),
        transloco.translate('routeDetail.faq.vehiclesA', { classes: this.vehicleClasses }),
      ],
      [
        transloco.translate('routeDetail.faq.seasonQ'),
        this.season
          ? transloco.translate('routeDetail.faq.seasonA', { range: this.season })
          : transloco.translate('routeDetail.faq.seasonYearRound'),
      ],
      [
        transloco.translate('routeDetail.faq.bookingQ'),
        transloco.translate('routeDetail.faq.bookingA'),
      ],
    ];

    return [
      {
        '@context': 'https://schema.org',
        '@type': 'TouristTrip',
        name: route.titleEn,
        description: route.summaryEn,
        url,
        inLanguage: DEFAULT_LOCALE,
        provider: { '@type': 'Organization', name: brand },
        ...(aggregateRating ? { aggregateRating } : {}),
        ...(route.stops.length
          ? {
              itinerary: {
                '@type': 'ItemList',
                itemListElement: route.stops.map((stop, index) => ({
                  '@type': 'ListItem',
                  position: index + 1,
                  item: {
                    '@type': 'TouristAttraction',
                    name: stop.place.nameEn,
                    ...(stop.place.descriptionEn ? { description: stop.place.descriptionEn } : {}),
                  },
                })),
              },
            }
          : {}),
        ...(route.prices.length
          ? {
              offers: route.prices.map((price) => ({
                '@type': 'Offer',
                name: price.vehicleClassNameEn,
                price: price.priceGel,
                priceCurrency: 'GEL',
                url,
              })),
            }
          : {}),
      },
      {
        '@context': 'https://schema.org',
        '@type': 'FAQPage',
        mainEntity: faq.map(([question, answer]) => ({
          '@type': 'Question',
          name: question,
          acceptedAnswer: { '@type': 'Answer', text: answer },
        })),
      },
      {
        '@context': 'https://schema.org',
        '@type': 'BreadcrumbList',
        itemListElement: [
          {
            '@type': 'ListItem',
            position: 1,
            name: transloco.translate('routes.title'),
            item: seo.absoluteUrlFor('routes'),
          },
          { '@type': 'ListItem', position: 2, name: route.titleEn, item: url },
        ],
      },
    ];
  }

  protected bookQueryParams(): Record<string, string> {
    return this.route ? { route: this.route.slug } : {};
  }

  protected stars(rating: number): string {
    return '★'.repeat(rating);
  }
}
