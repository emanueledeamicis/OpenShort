import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, BehaviorSubject, tap } from 'rxjs';

export interface AuthResponse {
    token: string;
    email: string | null;
    userName: string;
}

export interface InitialSetupStatus {
    isSetupRequired: boolean;
    userName: string;
}

interface SavedRedirect {
    url: string;
    userId: string | null;
}

interface TokenPayload {
    exp?: number;
    nameid?: string;
    sub?: string;
}

@Injectable({
    providedIn: 'root'
})
export class AuthService {
    private apiUrl = '/api/auth';
    private tokenStorageKey = 'auth_token';
    // Both in sessionStorage, so that they are kept for the tab and reloading the sign in page does not lose them
    private redirectStorageKey = 'auth_redirect_url';
    private expiredStorageKey = 'auth_session_expired';
    // Created before the token is read: reading a token that is no longer valid signs out, and signing out sets this state
    private isAuthenticatedSubject = new BehaviorSubject<boolean>(false);
    // The user of the session that expired, if known: the page to return to is only for them
    private endedSessionUserId: string | null = null;

    constructor(private http: HttpClient) {
        this.isAuthenticatedSubject.next(!!this.getToken());
    }

    // The code is the one of the authenticator app, or a recovery code: only for accounts with two-factor authentication
    login(identifier: string, password: string, code?: string): Observable<AuthResponse> {
        const request = code ? { identifier, password, code } : { identifier, password };

        return this.http.post<AuthResponse>(`${this.apiUrl}/login`, request).pipe(
            tap(response => this.handleAuthSuccess(response))
        );
    }

    getInitialSetupStatus(): Observable<InitialSetupStatus> {
        return this.http.get<InitialSetupStatus>(`${this.apiUrl}/setup-status`);
    }

    setupAdmin(password: string, confirmPassword: string): Observable<AuthResponse> {
        return this.http.post<AuthResponse>(`${this.apiUrl}/setup-admin`, { password, confirmPassword }).pipe(
            tap(response => this.handleAuthSuccess(response))
        );
    }

    logout(): void {
        this.endSession(false);
    }

    // The token expired, cannot be read or is no longer accepted by the API
    expireSession(): void {
        this.endSession(true);
    }

    // True after a session expired, until the user signs in or out, or the sign in page forgets it
    isSessionExpired(): boolean {
        return sessionStorage.getItem(this.expiredStorageKey) !== null;
    }

    // The user has an answer to an attempt to sign in, which takes the place of the notice
    forgetSessionExpired(): void {
        sessionStorage.removeItem(this.expiredStorageKey);
    }

    // The internal page to open after signing in: only a path of the dashboard, and only for the user whose
    // session ended, when known. Another user may not be allowed to open it.
    get redirectUrl(): string | null {
        const saved = this.readSavedRedirect();
        if (!saved || !this.isInternalPath(saved.url)) {
            return null;
        }

        const currentUserId = this.getCurrentUserId();
        return saved.userId && currentUserId && saved.userId !== currentUserId ? null : saved.url;
    }

    set redirectUrl(url: string | null) {
        if (url && this.isInternalPath(url)) {
            const saved: SavedRedirect = { url, userId: this.endedSessionUserId };
            sessionStorage.setItem(this.redirectStorageKey, JSON.stringify(saved));
        } else {
            sessionStorage.removeItem(this.redirectStorageKey);
        }
    }

    isAuthenticated(): boolean {
        return !!this.getToken();
    }

    isAuthenticated$(): Observable<boolean> {
        return this.isAuthenticatedSubject.asObservable();
    }

    getToken(): string | null {
        const token = localStorage.getItem(this.tokenStorageKey);
        if (!token) {
            return null;
        }

        if (!this.isTokenValid(token)) {
            this.expireSession();
            return null;
        }

        return token;
    }

    getCurrentUserId(): string | null {
        const payload = this.getTokenPayload();
        return payload?.nameid || payload?.sub || null;
    }

    private handleAuthSuccess(response: AuthResponse): void {
        if (response?.token) {
            localStorage.setItem(this.tokenStorageKey, response.token);
            this.endedSessionUserId = null;
            this.forgetSessionExpired();
            this.isAuthenticatedSubject.next(true);
        }
    }

    private endSession(expired: boolean): void {
        this.endedSessionUserId = expired ? this.getCurrentUserId() : null;
        localStorage.removeItem(this.tokenStorageKey);
        if (expired) {
            sessionStorage.setItem(this.expiredStorageKey, 'true');
        } else {
            this.forgetSessionExpired();
        }
        this.isAuthenticatedSubject.next(false);
        // The page to return to belongs to the session that just ended
        this.redirectUrl = null;
    }

    private readSavedRedirect(): SavedRedirect | null {
        try {
            const saved = JSON.parse(sessionStorage.getItem(this.redirectStorageKey) ?? 'null') as SavedRedirect | null;
            return typeof saved?.url === 'string' ? saved : null;
        } catch {
            return null;
        }
    }

    private isInternalPath(url: string): boolean {
        return url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/\\')
            && url !== '/login' && !url.startsWith('/login?') && !url.startsWith('/login/');
    }

    private isTokenValid(token: string): boolean {
        const payload = this.parseTokenPayload(token);
        if (!payload || typeof payload.exp !== 'number') {
            return false;
        }

        return payload.exp * 1000 > Date.now();
    }

    private getTokenPayload(): TokenPayload | null {
        const token = localStorage.getItem(this.tokenStorageKey);
        if (!token) {
            return null;
        }

        return this.parseTokenPayload(token);
    }

    private parseTokenPayload(token: string): TokenPayload | null {
        try {
            const payloadBase64 = token.split('.')[1];
            if (!payloadBase64) {
                return null;
            }

            const normalizedPayload = payloadBase64.replace(/-/g, '+').replace(/_/g, '/');
            const payloadJson = atob(normalizedPayload.padEnd(Math.ceil(normalizedPayload.length / 4) * 4, '='));
            return JSON.parse(payloadJson) as TokenPayload;
        } catch {
            return null;
        }
    }
}
