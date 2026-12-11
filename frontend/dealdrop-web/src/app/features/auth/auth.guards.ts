import { inject } from '@angular/core';
import { CanActivateFn, PRIMARY_OUTLET, Router, UrlSegmentGroup, UrlTree } from '@angular/router';
import { AuthService, Role } from './auth.service';

export function homeFor(role: Role): string {
  return role === 'Customer' ? '/deals' : '/staff/dashboard';
}

export function requireRole(...roles: Role[]): CanActivateFn {
  return async (_route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    const user = await auth.checkSession();
    if (!user) {
      return router.createUrlTree(['/login'], {
        queryParams: {
          returnUrl: state.url,
          ...(auth.state().status === 'unavailable' && { unavailable: true }),
        },
      });
    }
    return roles.includes(user.role) || router.parseUrl(homeFor(user.role));
  };
}

export function loginDestination(router: Router, role: Role, returnUrl: string | null): UrlTree {
  const fallback = router.parseUrl(homeFor(role));
  if (
    !returnUrl?.startsWith('/') ||
    /[\\\u0000-\u001f\u007f]/.test(returnUrl) ||
    returnUrl.startsWith('//')
  ) {
    return fallback;
  }
  const requested = router.parseUrl(returnUrl);
  const segments: string[] = [];
  let group: UrlSegmentGroup | undefined = requested.root;
  while (group) {
    if (Object.keys(group.children).some((outlet) => outlet !== PRIMARY_OUTLET)) {
      return fallback;
    }
    segments.push(...group.segments.map(({ path }) => path));
    group = group.children[PRIMARY_OUTLET];
  }

  const [section, page] = segments;
  if (section === 'account' || section === 'deals') return requested;
  if (
    role === 'Customer' &&
    (section === 'my-reservations' ||
      section === 'checkout' ||
      section === 'my-orders' ||
      section === 'my-waitlist')
  )
    return requested;
  if (role !== 'Customer' && section === 'staff' && (page !== 'users' || role === 'Admin'))
    return requested;
  return fallback;
}

export const anonymousOnly: CanActivateFn = async (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const user = await auth.checkSession();
  return !user || loginDestination(router, user.role, route.queryParamMap.get('returnUrl'));
};
