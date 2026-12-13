import { HttpClient } from '@angular/common/http';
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
});
