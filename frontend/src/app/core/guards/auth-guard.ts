import { inject } from '@angular/core';
import { CanActivateChildFn, CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';

// On the parent route of the internal pages, for entering them (canActivate) and for moving from one to
// another (canActivateChild): a token that expired while the dashboard was open ends the session before
// the next page starts and calls the API.
export const authGuard: CanActivateFn & CanActivateChildFn = (route, state) => {
  const authService = inject(AuthService);
  const router = inject(Router);

  if (authService.isAuthenticated()) {
    return true;
  }

  // Set after the check: reading a token that expired ends the session, which clears the page to return to
  authService.redirectUrl = state.url;
  return router.createUrlTree(['/login']);
};
