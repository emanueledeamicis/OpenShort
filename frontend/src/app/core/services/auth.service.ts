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
    private redirectStorageKey = 'auth_redirect_url';
    // Created before the token is read: reading a token that is no longer valid signs out, and signing out sets this state
    private isAuthenticatedSubject = new BehaviorSubject<boolean>(false);
    // The session ended without the user signing out: the sign in page says so, once
    private sessionExpired = false;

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

    // True once after a session expired, until the next sign in
    takeSessionExpired(): boolean {
        const expired = this.sessionExpired;
        this.sessionExpired = false;
        return expired;
    }

    // The internal page to open after signing in. Kept for the tab, so that reloading the sign in page
    // does not lose it; only a path of the dashboard is kept.
    get redirectUrl(): string | null {
        return sessionStorage.getItem(this.redirectStorageKey);
    }

    set redirectUrl(url: string | null) {
        if (url && this.isInternalPath(url)) {
            sessionStorage.setItem(this.redirectStorageKey, url);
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
            this.sessionExpired = false;
            this.isAuthenticatedSubject.next(true);
        }
    }

    private endSession(expired: boolean): void {
        localStorage.removeItem(this.tokenStorageKey);
        this.sessionExpired = expired;
        this.isAuthenticatedSubject.next(false);
        // The page to return to belongs to the session that just ended
        this.redirectUrl = null;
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
