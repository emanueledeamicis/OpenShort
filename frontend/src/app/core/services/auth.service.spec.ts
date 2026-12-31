import { HttpClient, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';

// A token with the given expiry, in seconds from now: the dashboard reads only its payload
function tokenExpiringIn(seconds: number, nameid = 'admin-id'): string {
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + seconds, nameid }))
        .replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

    return `header.${payload}.signature`;
}

describe('AuthService', () => {
    // The requests are not used by these tests
    const createService = () => new AuthService({} as HttpClient);

    afterEach(() => {
        localStorage.clear();
        sessionStorage.clear();
    });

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
        it('is told when the saved token is no longer valid, also after a reload, until forgotten', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(-60));
            createService();

            const service = createService();

            expect(service.isSessionExpired()).toBe(true);
            service.forgetSessionExpired();
            expect(service.isSessionExpired()).toBe(false);
        });

        it('is told when the API no longer accepts the token', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(3600));
            const service = createService();

            service.expireSession();

            expect(localStorage.getItem('auth_token')).toBeNull();
            expect(service.isAuthenticated()).toBe(false);
            expect(service.isSessionExpired()).toBe(true);
        });

        it('is not told on a first visit', () => {
            expect(createService().isSessionExpired()).toBe(false);
        });

        it('is not told after signing out', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(-60));
            const service = createService();

            service.logout();

            expect(service.isSessionExpired()).toBe(false);
        });

        it('is no longer told after signing in', () => {
            localStorage.setItem('auth_token', tokenExpiringIn(-60));
            TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
            const service = new AuthService(TestBed.inject(HttpClient));

            service.login('admin', 'password').subscribe();
            TestBed.inject(HttpTestingController).expectOne('/api/auth/login')
                .flush({ token: tokenExpiringIn(3600), email: null, userName: 'admin' });

            expect(service.isAuthenticated()).toBe(true);
            expect(service.isSessionExpired()).toBe(false);
        });
    });

    describe('page to return to', () => {
        it('is kept for the tab, so that reloading the sign in page does not lose it', () => {
            createService().redirectUrl = '/links';

            expect(createService().redirectUrl).toBe('/links');
        });

        it.each(['https://example.com/', '//example.com/', '/\\example.com/', 'links', '/login', '/login?x=1'])(
            'is not kept for %s', url => {
                const service = createService();
                service.redirectUrl = '/links';

                service.redirectUrl = url;

                expect(service.redirectUrl).toBeNull();
            });

        it.each(['not json', '"text"', '{"url":"//example.com/","userId":null}', '{"url":5}'])(
            'is not read from a saved value that is not a page of the dashboard: %s', saved => {
                sessionStorage.setItem('auth_redirect_url', saved);

                expect(createService().redirectUrl).toBeNull();
            });

        it.each([
            ['the same user', 'admin-id', '/users'],
            ['another user', 'other-id', null]
        ])('after a session that expired, for %s who signs in', (_, userId, expected) => {
            localStorage.setItem('auth_token', tokenExpiringIn(-60));
            createService().redirectUrl = '/users';

            // The sign in page was reloaded, and the user signed in
            localStorage.setItem('auth_token', tokenExpiringIn(3600, userId));

            expect(createService().redirectUrl).toBe(expected);
        });

        it.each([
            ['signing out', (service: AuthService) => service.logout()],
            ['a session that expired', (service: AuthService) => service.expireSession()]
        ])('is cleared by %s', (_, end) => {
            localStorage.setItem('auth_token', tokenExpiringIn(3600));
            const service = createService();
            service.redirectUrl = '/links';

            end(service);

            expect(service.redirectUrl).toBeNull();
        });
    });
});
