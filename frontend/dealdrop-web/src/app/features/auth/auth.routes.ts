import { Routes } from '@angular/router';
import { placeholderRoute } from '../../shared/page-placeholder/page-placeholder';

export const authRoutes: Routes = [
  placeholderRoute('login', 'Log in'),
  placeholderRoute('register', 'Register'),
];
