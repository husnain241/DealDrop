import { Routes } from '@angular/router';
import { requireRole } from '../auth/auth.guards';
import { placeholderRoute } from '../../shared/page-placeholder/page-placeholder';

export const staffRoutes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  {
    path: 'dashboard',
    title: 'Dashboard | DealDrop',
    loadComponent: () => import('./staff-dashboard').then((m) => m.StaffDashboard),
  },
  {
    path: 'deals',
    title: 'Deal management | DealDrop',
    loadComponent: () => import('../deals/staff-deal-list').then((m) => m.StaffDealList),
  },
  {
    path: 'deals/create',
    title: 'Create deal | DealDrop',
    loadComponent: () => import('../deals/staff-deal-form').then((m) => m.StaffDealForm),
  },
  {
    path: 'deals/:id/edit',
    title: 'Edit deal | DealDrop',
    loadComponent: () => import('../deals/staff-deal-form').then((m) => m.StaffDealForm),
  },
  {
    path: 'deals/:id',
    title: 'Deal details | DealDrop',
    loadComponent: () => import('../deals/staff-deal-detail').then((m) => m.StaffDealDetail),
  },
  {
    path: 'reservations',
    title: 'Reservations | DealDrop',
    data: { staff: true },
    loadComponent: () => import('../reservations/reservation-list').then((m) => m.ReservationList),
  },
  {
    path: 'reservations/:id',
    title: 'Reservation details | DealDrop',
    data: { staff: true },
    loadComponent: () =>
      import('../reservations/reservation-detail').then((m) => m.ReservationDetail),
  },
  {
    path: 'deals/:id/waitlist',
    title: 'Deal waitlist | DealDrop',
    loadComponent: () => import('../waitlist/staff-waitlist').then((m) => m.StaffWaitlist),
  },
  {
    path: 'deals/:id/ledger',
    title: 'Stock ledger | DealDrop',
    loadComponent: () => import('../deals/staff-ledger').then((m) => m.StaffLedger),
  },
  {
    path: 'deals/:id/reconciliation',
    title: 'Inventory reconciliation | DealDrop',
    loadComponent: () => import('../deals/staff-reconciliation').then((m) => m.StaffReconciliation),
  },
  {
    path: 'deals/:id/analytics',
    title: 'Deal analytics | DealDrop',
    loadComponent: () => import('../analytics/staff-analytics').then((m) => m.StaffAnalytics),
  },
  {
    path: 'users',
    canActivateChild: [requireRole('Admin')],
    children: [
      {
        path: '',
        title: 'User management | DealDrop',
        loadComponent: () => import('../users/user-list').then((m) => m.UserList),
      },
      {
        path: 'create',
        title: 'Create staff account | DealDrop',
        loadComponent: () => import('../users/create-staff').then((m) => m.CreateStaff),
      },
      {
        path: ':id',
        title: 'User details | DealDrop',
        loadComponent: () => import('../users/user-detail').then((m) => m.UserDetail),
      },
    ],
  },
  placeholderRoute('stock-ledger', 'Stock ledger', 'Choose a deal to view its stock ledger.', {
    url: '/staff/deals',
    label: 'Go to deal management',
  }),
  placeholderRoute(
    'reconciliation',
    'Reconciliation',
    'Choose a deal to reconcile its inventory.',
    { url: '/staff/deals', label: 'Go to deal management' },
  ),
  placeholderRoute('**', 'Page not found', 'Check the address or return to the staff dashboard.', {
    url: '/staff/dashboard',
    label: 'Back to dashboard',
  }),
];
