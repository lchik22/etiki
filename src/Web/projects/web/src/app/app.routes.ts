import { inject } from '@angular/core';
import { CanMatchFn, Route, Routes, UrlSegment } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';

import { cancellationPolicyResolver } from './booking/booking-resolvers';
import { driverResolver, driversResolver } from './catalog/driver-resolvers';
import { routeDetailResolver, routesResolver } from './catalog/route-resolvers';
import { contentPageResolver, guidesResolver } from './content/content-resolvers';
import { DEFAULT_LOCALE, isSupportedLocale } from './locales';

/**
 * Matches only supported locale prefixes and activates the matched language,
 * so unsupported prefixes fall through to the not-found route.
 */
const localeMatcher: CanMatchFn = (_route: Route, segments: UrlSegment[]) => {
  const locale = segments[0]?.path ?? '';
  if (!isSupportedLocale(locale)) {
    return false;
  }
  inject(TranslocoService).setActiveLang(locale);
  return true;
};

export const routes: Routes = [
  { path: '', redirectTo: DEFAULT_LOCALE, pathMatch: 'full' },
  {
    path: ':locale',
    canMatch: [localeMatcher],
    children: [
      {
        path: '',
        loadComponent: () => import('./pages/home/home').then((m) => m.HomePage),
        resolve: { routes: routesResolver },
      },
      {
        path: 'routes',
        loadComponent: () => import('./pages/routes/routes').then((m) => m.RoutesPage),
        resolve: { routes: routesResolver },
        // Theme switching only changes ?tag=, which must re-run the resolver.
        runGuardsAndResolvers: 'paramsOrQueryParamsChange',
      },
      {
        path: 'routes/:slug',
        loadComponent: () =>
          import('./pages/route-detail/route-detail').then((m) => m.RouteDetailPage),
        resolve: { routeDetail: routeDetailResolver },
      },
      {
        path: 'drivers',
        loadComponent: () => import('./pages/drivers/drivers').then((m) => m.DriversPage),
        resolve: { drivers: driversResolver },
      },
      {
        path: 'drivers/:id',
        loadComponent: () =>
          import('./pages/driver-profile/driver-profile').then((m) => m.DriverProfilePage),
        resolve: { driver: driverResolver },
      },
      {
        path: 'book',
        loadComponent: () =>
          import('./pages/book-booking/book-booking').then((m) => m.BookBookingPage),
      },
      {
        path: 'bookings/manage',
        loadComponent: () =>
          import('./pages/manage-booking/manage-booking').then((m) => m.ManageBookingPage),
      },
      {
        path: 'reviews/submit',
        loadComponent: () =>
          import('./pages/submit-review/submit-review').then((m) => m.SubmitReviewPage),
      },
      {
        path: 'custom-trip',
        loadComponent: () =>
          import('./pages/custom-trip/custom-trip').then((m) => m.CustomTripPage),
      },
      {
        path: 'drive-with-us',
        loadComponent: () =>
          import('./pages/drive-with-us/drive-with-us').then((m) => m.DriveWithUsPage),
      },
      {
        path: 'about',
        loadComponent: () => import('./pages/about/about').then((m) => m.AboutPage),
      },
      {
        // The prose is authored content like the other legal pages, but the
        // refund table is generated from the tiers the API publishes, so this
        // page is a route of its own rather than a bare slug.
        path: 'cancellation-policy',
        loadComponent: () =>
          import('./pages/cancellation-policy/cancellation-policy').then(
            (m) => m.CancellationPolicyPage,
          ),
        resolve: {
          page: contentPageResolver('page', 'cancellation-policy'),
          policy: cancellationPolicyResolver,
        },
      },
      {
        path: 'guides',
        loadComponent: () => import('./pages/guides/guides').then((m) => m.GuidesPage),
        resolve: { guides: guidesResolver },
      },
      {
        path: 'guides/:slug',
        loadComponent: () =>
          import('./pages/guide-detail/guide-detail').then((m) => m.GuideDetailPage),
        resolve: { guide: contentPageResolver('guide') },
      },
      {
        // Editorial pages own the bare locale path, so legal text and the
        // insurance rules read as /en/<slug> rather than a nested prefix. It
        // must stay last: every route above it is a real page, and this one
        // would otherwise swallow them. An unknown slug renders not-found.
        path: ':slug',
        loadComponent: () =>
          import('./pages/content-page/content-page').then((m) => m.ContentPageComponent),
        resolve: { page: contentPageResolver('page') },
      },
    ],
  },
  {
    path: '**',
    loadComponent: () => import('./pages/not-found/not-found').then((m) => m.NotFoundPage),
  },
];
