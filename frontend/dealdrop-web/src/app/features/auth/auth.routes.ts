import { Routes } from '@angular/router';
import { anonymousOnly } from './auth.guards';

export const authRoutes: Routes = [
  {
    path: 'login',
    title: 'Log in | DealDrop',
    canActivate: [anonymousOnly],
    loadComponent: () => import('./auth-page').then((m) => m.AuthPage),
  },
  {
    path: 'register',
    title: 'Register | DealDrop',
    canActivate: [anonymousOnly],
    data: { registration: true },
    loadComponent: () => import('./auth-page').then((m) => m.AuthPage),
  },
];
