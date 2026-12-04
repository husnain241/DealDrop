import { Routes } from '@angular/router';
import { placeholderRoute } from '../../shared/page-placeholder/page-placeholder';

export const reservationRoutes: Routes = [
  placeholderRoute('', 'My reservations'),
  placeholderRoute(':id', 'Reservation details'),
];
