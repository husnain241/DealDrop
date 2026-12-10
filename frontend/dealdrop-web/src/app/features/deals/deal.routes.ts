import { Routes } from '@angular/router';

export const dealRoutes: Routes = [
  {
    path: '',
    title: 'Deals | DealDrop',
    loadComponent: () => import('./public-deals').then((m) => m.PublicDeals),
  },
  {
    path: ':id',
    title: 'Deal details | DealDrop',
    loadComponent: () => import('./public-deals').then((m) => m.PublicDeals),
  },
];
