import { authGuard } from './core/guards/auth-guard';
import { routes } from './app.routes';

describe('routes', () => {
    // Entering the internal pages, and moving from one to another
    it('check the session on every internal page', () => {
        const internal = routes.find(route => route.path === '' && route.children);

        expect(internal?.canActivate).toContain(authGuard);
        expect(internal?.canActivateChild).toContain(authGuard);
    });

    it('leave only the sign in page outside', () => {
        const outside = routes.filter(route => !route.children && !route.redirectTo).map(route => route.path);

        expect(outside).toEqual(['login']);
    });
});
