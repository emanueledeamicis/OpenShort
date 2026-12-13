import { expect, test } from '@playwright/test';

// A browser that kept the session of an earlier visit, and comes back after it expired
test.use({ storageState: { cookies: [], origins: [] } });

function tokenExpiredAt(seconds: number): string {
    const payload = Buffer.from(JSON.stringify({ exp: seconds, nameid: 'admin-id' })).toString('base64url');
    return `header.${payload}.signature`;
}

test('an expired session opens the sign in page', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', error => errors.push(error.message));
    // An error while the dashboard starts is caught by Angular and written to the console
    page.on('console', message => {
        if (message.type() === 'error') {
            errors.push(message.text());
        }
    });

    const expired = tokenExpiredAt(Math.floor(Date.now() / 1000) - 60);
    await page.addInitScript(token => {
        // Only on the first load: the dashboard removes the token, and must not find it again
        if (!sessionStorage.getItem('e2e-token-set')) {
            sessionStorage.setItem('e2e-token-set', 'yes');
            localStorage.setItem('auth_token', token);
        }
    }, expired);

    await page.goto('/links');

    await page.waitForURL('**/login');
    await expect(page.getByRole('button', { name: 'Sign In' })).toBeVisible();
    expect(await page.evaluate(() => localStorage.getItem('auth_token'))).toBeNull();
    expect(errors).toEqual([]);
});
