import { Routes } from '@angular/router';
export const checkoutRoutes: Routes = [
  {
    path: ':reservationId',
    title: 'Checkout | DealDrop',
    loadComponent: () => import('./checkout-page').then((m) => m.CheckoutPage),
  },
];

export const orderRoutes: Routes = [
  {
    path: '',
    title: 'My orders | DealDrop',
    loadComponent: () => import('./order-pages').then((m) => m.OrdersPage),
  },
  {
    path: ':id',
    title: 'Order details | DealDrop',
    loadComponent: () => import('./order-pages').then((m) => m.OrderDetail),
  },
];
