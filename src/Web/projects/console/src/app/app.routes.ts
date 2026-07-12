import { Routes } from '@angular/router';

import { adminGuard, loginPageGuard } from './core/guards';

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [loginPageGuard],
    loadComponent: () => import('./pages/login/login').then((m) => m.LoginPage),
  },
  {
    path: '',
    canActivate: [adminGuard],
    loadComponent: () => import('./pages/shell/shell').then((m) => m.ShellPage),
  },
  { path: '**', redirectTo: '' },
];
