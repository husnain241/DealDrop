import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: 'staff',
    loadComponent: () => import('./layouts/staff-layout/staff-layout').then((m) => m.StaffLayout),
    loadChildren: () => import('./features/staff/staff.routes').then((m) => m.staffRoutes),
  },
  {
    path: '',
    loadComponent: () =>
      import('./layouts/customer-layout/customer-layout').then((m) => m.CustomerLayout),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'deals' },
      {
        path: 'deals',
        loadChildren: () => import('./features/deals/deal.routes').then((m) => m.dealRoutes),
      },
      {
        path: 'my-reservations',
        loadChildren: () =>
          import('./features/reservations/reservation.routes').then((m) => m.reservationRoutes),
      },
      {
        path: 'checkout',
        loadChildren: () =>
          import('./features/checkout/checkout.routes').then((m) => m.checkoutRoutes),
      },
      {
        path: '',
        loadChildren: () => import('./features/auth/auth.routes').then((m) => m.authRoutes),
      },
      {
        path: '**',
        title: 'Page not found | DealDrop',
        loadComponent: () =>
          import('./shared/page-placeholder/page-placeholder').then((m) => m.PagePlaceholder),
        data: {
          title: 'Page not found',
          message: 'Check the address or return to Deals.',
          link: { url: '/deals', label: 'Back to deals' },
        },
      },
    ],
  },
];
