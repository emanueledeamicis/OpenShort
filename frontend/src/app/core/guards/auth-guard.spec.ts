import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';
import { authGuard } from './auth-guard';

function tokenExpiringIn(seconds: number): string {
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + seconds }))
        .replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

    return `header.${payload}.signature`;
}

@Component({ template: '' })
class PageComponent { }

describe('authGuard', () => {
    let router: Router;
    let auth: AuthService;

    beforeEach(() => {
        TestBed.configureTestingModule({
            providers: [
                provideRouter([
                    { path: 'login', component: PageComponent },
                    {
                        path: '',
                        canActivate: [authGuard],
                        canActivateChild: [authGuard],
                        children: [
                            { path: 'domains', component: PageComponent },
                            { path: 'links', component: PageComponent }
                        ]
                    }
                ])
            ]
        });

        router = TestBed.inject(Router);
        auth = TestBed.inject(AuthService);
    });

    afterEach(() => {
        localStorage.clear();
        sessionStorage.clear();
    });

    it('opens an internal page with a valid token', async () => {
        localStorage.setItem('auth_token', tokenExpiringIn(3600));

        await router.navigateByUrl('/links');

        expect(router.url).toBe('/links');
    });

    it('opens the sign in page without a token, and keeps the page asked for', async () => {
        await router.navigateByUrl('/links?search=abc');

        expect(router.url).toBe('/login');
        expect(auth.redirectUrl).toBe('/links?search=abc');
        expect(auth.takeSessionExpired()).toBe(false);
    });

    // Until now only entering the internal pages was checked, not moving from one to another
    it('ends the session when the token expired while moving to another internal page', async () => {
        localStorage.setItem('auth_token', tokenExpiringIn(3600));
        await router.navigateByUrl('/domains');

        localStorage.setItem('auth_token', tokenExpiringIn(-60));
        await router.navigateByUrl('/links');

        expect(router.url).toBe('/login');
        expect(localStorage.getItem('auth_token')).toBeNull();
        expect(auth.redirectUrl).toBe('/links');
        expect(auth.takeSessionExpired()).toBe(true);
    });
});
