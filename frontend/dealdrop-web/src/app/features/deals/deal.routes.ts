import { Routes } from '@angular/router';
import { placeholderRoute } from '../../shared/page-placeholder/page-placeholder';

export const dealRoutes: Routes = [
  placeholderRoute('', 'Deals'),
  placeholderRoute(':id', 'Deal details'),
];
