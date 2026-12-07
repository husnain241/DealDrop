import { HttpErrorResponse } from '@angular/common/http';

export function authError(error: unknown, action: 'register' | 'login' | 'logout'): string {
  if (!(error instanceof HttpErrorResponse)) {
    return 'We could not confirm your session. Refresh this page before trying again.';
  }
  switch (error.status) {
    case 0:
      return action === 'logout'
        ? 'We could not confirm sign-out. Check your connection and try again.'
        : 'Could not connect to DealDrop. Check your connection and try again.';
    case 400:
      return error.error?.code === 'CSRF_VALIDATION_FAILED'
        ? 'Your security token changed. Please try again.'
        : 'Check the information you entered. Choose a less common password if registering.';
    case 401:
      return action === 'login' ? 'Email or password is incorrect.' : 'Your session has ended.';
    case 403:
      return 'You do not have permission to perform this action.';
    case 409:
      return action === 'register'
        ? 'An account already uses that email address.'
        : 'The account changed. Please try again.';
    case 429:
      return 'Too many attempts. Wait a minute and try again.';
    default:
      return action === 'logout'
        ? 'We could not confirm sign-out. Please try again.'
        : 'DealDrop is temporarily unavailable. Please try again.';
  }
}
