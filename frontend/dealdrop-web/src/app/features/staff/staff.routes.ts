import { Routes } from '@angular/router';
import { requireRole } from '../auth/auth.guards';
import { placeholderRoute } from '../../shared/page-placeholder/page-placeholder';

export const staffRoutes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  placeholderRoute('dashboard', 'Dashboard'),
  placeholderRoute('deals', 'Deal management'),
  placeholderRoute('deals/create', 'Create deal'),
  placeholderRoute('deals/:id/edit', 'Edit deal'),
  placeholderRoute('reservations', 'Reservations'),
  placeholderRoute('deals/:id/ledger', 'Stock ledger'),
  placeholderRoute('deals/:id/reconciliation', 'Reconciliation'),
  { ...placeholderRoute('users', 'User management'), canActivate: [requireRole('Admin')] },
  placeholderRoute(
    'stock-ledger',
    'Stock ledger',
    'Stock ledger is not implemented yet. This view will use a selected deal.',
    { url: '/staff/deals', label: 'Go to deal management' },
  ),
  placeholderRoute(
    'reconciliation',
    'Reconciliation',
    'Reconciliation is not implemented yet. This view will use a selected deal.',
    { url: '/staff/deals', label: 'Go to deal management' },
  ),
  placeholderRoute('**', 'Page not found', 'Check the address or return to the staff dashboard.', {
    url: '/staff/dashboard',
    label: 'Back to dashboard',
  }),
];
