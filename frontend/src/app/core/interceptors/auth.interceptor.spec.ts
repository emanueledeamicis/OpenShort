import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';
import { authInterceptor } from './auth.interceptor';

function tokenExpiringIn(seconds: number): string {
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + seconds }))
        .replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

    return `header.${payload}.signature`;
}

describe('authInterceptor', () => {
    let http: HttpClient;
    let api: HttpTestingController;
    let auth: AuthService;
    let router: Router;

    async function openPage(token: string | null): Promise<void> {
        if (token) {
            localStorage.setItem('auth_token', token);
        }

        TestBed.configureTestingModule({
            providers: [
                provideRouter([{ path: 'login', children: [] }, { path: 'links', children: [] }]),
                provideHttpClient(withInterceptors([authInterceptor])),
                provideHttpClientTesting()
            ]
        });

        http = TestBed.inject(HttpClient);
        api = TestBed.inject(HttpTestingController);
        auth = TestBed.inject(AuthService);
        router = TestBed.inject(Router);
        await router.navigateByUrl('/links');
    }

    function answer401(url: string): void {
        http.get(url).subscribe({ error: () => { } });
        api.expectOne(url).flush(null, { status: 401, statusText: 'Unauthorized' });
    }

    afterEach(() => {
        api.verify();
        localStorage.clear();
        sessionStorage.clear();
    });

    it('ends the session as expired when the API no longer accepts the token', async () => {
        await openPage(tokenExpiringIn(3600));

        answer401('/api/links');

        expect(localStorage.getItem('auth_token')).toBeNull();
        expect(auth.takeSessionExpired()).toBe(true);
        expect(auth.redirectUrl).toBe('/links');
    });

    // The token was removed by signing out in another tab
    it('does not tell of an expired session for a call sent without a token', async () => {
        await openPage(null);

        answer401('/api/links');

        expect(auth.takeSessionExpired()).toBe(false);
        expect(auth.redirectUrl).toBe('/links');
    });

    it('leaves the session alone when the sign in itself is refused', async () => {
        await openPage(tokenExpiringIn(3600));

        answer401('/api/auth/login');

        expect(localStorage.getItem('auth_token')).not.toBeNull();
        expect(auth.takeSessionExpired()).toBe(false);
        expect(auth.redirectUrl).toBeNull();
    });
});
