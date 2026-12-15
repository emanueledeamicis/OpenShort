import { HttpClient, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';

// A token with the given expiry, in seconds from now: the dashboard reads only its payload
function tokenExpiringIn(seconds: number): string {
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + seconds, nameid: 'admin-id' }))
        .replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

    return `header.${payload}.signature`;
}

describe('AuthService', () => {
    // The requests are not used by these tests
    const createService = () => new AuthService({} as HttpClient);

    afterEach(() => localStorage.clear());

    it('starts signed out without a token', async () => {
        const service = createService();

        expect(service.isAuthenticated()).toBe(false);
        expect(await firstValueFrom(service.isAuthenticated$())).toBe(false);
    });

    it('starts signed in with a valid token', async () => {
        localStorage.setItem('auth_token', tokenExpiringIn(3600));

        const service = createService();

        expect(service.isAuthenticated()).toBe(true);
        expect(await firstValueFrom(service.isAuthenticated$())).toBe(true);
    });

    // The dashboard was left blank: signing out on start used the state before it existed
    it.each([
        ['an expired token', tokenExpiringIn(-60)],
        ['a token it cannot read', 'not-a-token']
    ])('starts signed out with %s, and removes it', async (_, token) => {
        localStorage.setItem('auth_token', token);

        const service = createService();

        expect(localStorage.getItem('auth_token')).toBeNull();
        expect(service.isAuthenticated()).toBe(false);
        expect(await firstValueFrom(service.isAuthenticated$())).toBe(false);
    });

    describe('expired session', () => {
        it('is told once when the saved token is no longer valid', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(-60));

            const service = createService();

            expect(service.takeSessionExpired()).toBe(true);
            expect(service.takeSessionExpired()).toBe(false);
        });

        it('is told when the API no longer accepts the token', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(3600));
            const service = createService();

            service.expireSession();

            expect(localStorage.getItem('auth_token')).toBeNull();
            expect(service.isAuthenticated()).toBe(false);
            expect(service.takeSessionExpired()).toBe(true);
        });

        it('is not told on a first visit', () => {
            expect(createService().takeSessionExpired()).toBe(false);
        });

        it('is not told after signing out', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(-60));
            const service = createService();

            service.logout();

            expect(service.takeSessionExpired()).toBe(false);
        });

        it('is no longer told after signing in', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(-60));
            TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
            const service = new AuthService(TestBed.inject(HttpClient));

            service.login('admin', 'password').subscribe();
            TestBed.inject(HttpTestingController).expectOne('/api/auth/login')
                .flush({ token: tokenExpiringIn(3600), email: null, userName: 'admin' });

            expect(service.isAuthenticated()).toBe(true);
            expect(service.takeSessionExpired()).toBe(false);
        });
    });
});
