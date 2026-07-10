import { Routes } from '@angular/router';

import { fakeAuthGuard } from './fake-auth';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./pages/login/login').then((m) => m.LoginPage),
  },
  {
    path: '',
    canActivate: [fakeAuthGuard],
    loadComponent: () => import('./pages/shell/shell').then((m) => m.ShellPage),
  },
  { path: '**', redirectTo: '' },
];
