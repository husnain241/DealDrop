import { Routes } from '@angular/router';
import { requireRole } from './features/auth/auth.guards';

export const routes: Routes = [
  {
    path: 'staff',
    canActivate: [requireRole('Admin', 'DealManager')],
    canActivateChild: [requireRole('Admin', 'DealManager')],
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
        path: 'my-waitlist',
        title: 'My waitlist | DealDrop',
        canActivate: [requireRole('Customer')],
        loadComponent: () =>
          import('./features/waitlist/customer-waitlist').then((m) => m.CustomerWaitlist),
      },
      {
        path: 'my-reservations',
        canActivate: [requireRole('Customer')],
        canActivateChild: [requireRole('Customer')],
        loadChildren: () =>
          import('./features/reservations/reservation.routes').then((m) => m.reservationRoutes),
      },
      {
        path: 'checkout',
        canActivate: [requireRole('Customer')],
        canActivateChild: [requireRole('Customer')],
        loadChildren: () =>
          import('./features/checkout/checkout.routes').then((m) => m.checkoutRoutes),
      },
      {
        path: 'my-orders',
        canActivate: [requireRole('Customer')],
        canActivateChild: [requireRole('Customer')],
        loadChildren: () =>
          import('./features/checkout/checkout.routes').then((m) => m.orderRoutes),
      },
      {
        path: 'account',
        title: 'Account | DealDrop',
        canActivate: [requireRole('Customer', 'DealManager', 'Admin')],
        loadComponent: () => import('./features/auth/account-page').then((m) => m.AccountPage),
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
