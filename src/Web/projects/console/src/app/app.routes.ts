import { Routes } from '@angular/router';

import { adminGuard, driverGuard, loginPageGuard, pendingGuard } from './core/guards';

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [loginPageGuard],
    loadComponent: () => import('./pages/login/login').then((m) => m.LoginPage),
  },
  {
    path: 'register',
    canActivate: [loginPageGuard],
    loadComponent: () => import('./pages/register/register').then((m) => m.RegisterPage),
  },
  {
    path: 'verify-email',
    loadComponent: () => import('./pages/verify-email/verify-email').then((m) => m.VerifyEmailPage),
  },
  {
    path: 'pending',
    canActivate: [pendingGuard],
    loadComponent: () => import('./pages/pending/pending').then((m) => m.PendingPage),
  },
  {
    path: 'driver',
    canActivate: [driverGuard],
    loadComponent: () => import('./pages/driver-shell/driver-shell').then((m) => m.DriverShellPage),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'trips' },
      {
        path: 'trips',
        loadComponent: () =>
          import('./pages/driver-trips/driver-trips').then((m) => m.DriverTripsPage),
      },
      {
        path: 'trips/:id',
        loadComponent: () =>
          import('./pages/driver-trip-detail/driver-trip-detail').then(
            (m) => m.DriverTripDetailPage,
          ),
      },
      {
        path: 'availability',
        loadComponent: () =>
          import('./pages/driver-availability/driver-availability').then(
            (m) => m.DriverAvailabilityPage,
          ),
      },
      {
        path: 'earnings',
        loadComponent: () =>
          import('./pages/driver-earnings/driver-earnings').then((m) => m.DriverEarningsPage),
      },
      {
        path: 'profile',
        loadComponent: () =>
          import('./pages/driver-profile/driver-profile').then((m) => m.DriverProfilePage),
      },
      {
        path: 'telegram',
        loadComponent: () =>
          import('./pages/telegram-link/telegram-link').then((m) => m.TelegramLinkPage),
      },
    ],
  },
  {
    path: '',
    canActivate: [adminGuard],
    loadComponent: () => import('./pages/shell/shell').then((m) => m.ShellPage),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'bookings' },
      {
        path: 'bookings',
        loadComponent: () => import('./pages/bookings/bookings').then((m) => m.BookingsPage),
      },
      {
        path: 'bookings/new',
        loadComponent: () =>
          import('./pages/manual-booking/manual-booking').then((m) => m.ManualBookingPage),
      },
      {
        path: 'bookings/:id',
        loadComponent: () =>
          import('./pages/booking-detail/booking-detail').then((m) => m.BookingDetailPage),
      },
      {
        path: 'places',
        loadComponent: () => import('./pages/places/places').then((m) => m.PlacesPage),
      },
      {
        path: 'routes',
        loadComponent: () => import('./pages/routes/routes').then((m) => m.RoutesPage),
      },
      {
        path: 'routes/:id',
        loadComponent: () =>
          import('./pages/route-detail/route-detail').then((m) => m.RouteDetailPage),
      },
      {
        path: 'addons',
        loadComponent: () => import('./pages/addons/addons').then((m) => m.AddOnsPage),
      },
      {
        path: 'prices',
        loadComponent: () =>
          import('./pages/price-matrix/price-matrix').then((m) => m.PriceMatrixPage),
      },
      {
        path: 'drivers',
        loadComponent: () => import('./pages/drivers/drivers').then((m) => m.DriversPage),
      },
      {
        path: 'payouts',
        loadComponent: () => import('./pages/payouts/payouts').then((m) => m.PayoutsPage),
      },
      {
        path: 'drivers/:id',
        loadComponent: () =>
          import('./pages/driver-detail/driver-detail').then((m) => m.DriverDetailPage),
      },
      {
        path: 'content',
        loadComponent: () => import('./pages/content/content').then((m) => m.ContentPage),
      },
      {
        path: 'reviews',
        loadComponent: () => import('./pages/reviews/reviews').then((m) => m.ReviewsPage),
      },
      {
        // 'new' is matched before the :id route, so it cannot be read as an id.
        path: 'content/new',
        loadComponent: () =>
          import('./pages/content-detail/content-detail').then((m) => m.ContentDetailPage),
      },
      {
        path: 'content/:id',
        loadComponent: () =>
          import('./pages/content-detail/content-detail').then((m) => m.ContentDetailPage),
      },
      {
        path: 'audit',
        loadComponent: () => import('./pages/audit/audit').then((m) => m.AuditPage),
      },
      {
        path: 'privacy',
        loadComponent: () => import('./pages/privacy/privacy').then((m) => m.PrivacyPage),
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
