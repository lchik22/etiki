import { inject } from '@angular/core';
import { CanMatchFn, Route, Routes, UrlSegment } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';

import { driverResolver, driversResolver } from './catalog/driver-resolvers';
import { routeDetailResolver, routesResolver } from './catalog/route-resolvers';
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
        path: 'custom-trip',
        loadComponent: () =>
          import('./pages/custom-trip/custom-trip').then((m) => m.CustomTripPage),
      },
      {
        path: 'drive-with-us',
        loadComponent: () =>
          import('./pages/drive-with-us/drive-with-us').then((m) => m.DriveWithUsPage),
      },
    ],
  },
  {
    path: '**',
    loadComponent: () => import('./pages/not-found/not-found').then((m) => m.NotFoundPage),
  },
];
