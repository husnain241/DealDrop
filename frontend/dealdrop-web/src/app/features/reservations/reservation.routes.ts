import { Routes } from '@angular/router';

export const reservationRoutes: Routes = [
  {
    path: '',
    title: 'My reservations | DealDrop',
    loadComponent: () => import('./reservation-list').then((m) => m.ReservationList),
  },
  {
    path: ':id',
    title: 'Reservation details | DealDrop',
    loadComponent: () => import('./reservation-detail').then((m) => m.ReservationDetail),
  },
];
