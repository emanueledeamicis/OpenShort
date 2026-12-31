import { expect, Page, test } from '@playwright/test';
import { settings } from '../support/settings';

const expiredNotice = 'Session expired. Please sign in again.';

function tokenExpiringAt(seconds: number, nameid = 'admin-id'): string {
    const payload = Buffer.from(JSON.stringify({ exp: seconds, nameid })).toString('base64url');
    return `header.${payload}.signature`;
}

// Only on the first load: the dashboard removes the token, and must not find it again
async function keepToken(page: Page, token: string): Promise<void> {
    await page.addInitScript(saved => {
        if (!sessionStorage.getItem('e2e-token-set')) {
            sessionStorage.setItem('e2e-token-set', 'yes');
            localStorage.setItem('auth_token', saved);
        }
    }, token);
}

test.describe('a browser that kept the session of an earlier visit', () => {
    test.use({ storageState: { cookies: [], origins: [] } });

    test('opens the sign in page when the session has expired, and says so', async ({ page }) => {
        const errors: string[] = [];
        page.on('pageerror', error => errors.push(error.message));
        // An error while the dashboard starts is caught by Angular and written to the console
        page.on('console', message => {
            if (message.type() === 'error') {
                errors.push(message.text());
            }
        });

        await keepToken(page, tokenExpiringAt(Math.floor(Date.now() / 1000) - 60));
        await page.goto('/links');

        await page.waitForURL('**/login');
        await expect(page.getByRole('button', { name: 'Sign In' })).toBeVisible();
        await expect(page.getByText(expiredNotice)).toBeVisible();
        expect(await page.evaluate(() => localStorage.getItem('auth_token'))).toBeNull();
        expect(errors).toEqual([]);
    });

    test('opens the sign in page when the API no longer accepts the session, and says so', async ({ page }) => {
        // Not expired, but not signed by the instance: the API answers 401
        await keepToken(page, tokenExpiringAt(Math.floor(Date.now() / 1000) + 3600));
        await page.goto('/links');

        await page.waitForURL('**/login');
        await expect(page.getByText(expiredNotice)).toBeVisible();
    });

    test('hides the notice once the user tries to sign in', async ({ page }) => {
        await keepToken(page, tokenExpiringAt(Math.floor(Date.now() / 1000) - 60));
        await page.goto('/links');
        await expect(page.getByText(expiredNotice)).toBeVisible();

        // A user that does not exist, so that no account is locked, and a new one each time: the failed
        // attempts of a name are counted for a day, and slowed down after the first ones
        await page.locator('#identifier').fill(`nobody-${Date.now().toString(36)}`);
        await page.locator('#password').fill('Wrong-password-1');
        await page.getByRole('button', { name: 'Sign In' }).click();

        // The answer to the attempt takes the place of the notice
        await expect(page.getByText('Login failed. Please check your credentials.')).toBeVisible();
        await expect(page.getByText(expiredNotice)).toBeHidden();
    });
});

test('signing out opens the sign in page without the notice', async ({ page }) => {
    await page.goto('/dashboard');
    await page.getByRole('button', { name: 'Logout' }).click();

    await page.waitForURL('**/login');
    await expect(page.getByRole('button', { name: 'Sign In' })).toBeVisible();
    await expect(page.getByText(expiredNotice)).toBeHidden();
});

test('signing out in another tab opens the sign in page without the notice', async ({ page, context }) => {
    await page.goto('/domains');
    await expect(page.getByRole('button', { name: 'Add Domain' })).toBeVisible();

    const otherTab = await context.newPage();
    await otherTab.goto('/dashboard');
    await otherTab.getByRole('button', { name: 'Logout' }).click();
    await otherTab.waitForURL('**/login');

    // The first tab finds out at its next page
    await page.getByRole('link', { name: 'Links' }).click();

    await page.waitForURL('**/login');
    await expect(page.getByRole('button', { name: 'Sign In' })).toBeVisible();
    await expect(page.getByText(expiredNotice)).toBeHidden();
});

test.describe('a session that expires while the dashboard is open', () => {
    // The token of the shared session is replaced only in this page: the file of the session is not changed
    async function expireTheToken(page: Page): Promise<void> {
        // The user stays the same: the page asked for is opened again only for them
        const token = await page.evaluate(() => localStorage.getItem('auth_token')) ?? '';
        const payload = JSON.parse(Buffer.from(token.split('.')[1], 'base64url').toString());
        const expired = tokenExpiringAt(Math.floor(Date.now() / 1000) - 60, payload.nameid ?? payload.sub);
        await page.evaluate(saved => localStorage.setItem('auth_token', saved), expired);
    }

    test('ends at the next page, before the page calls the API', async ({ page }) => {
        await page.goto('/domains');
        await expect(page.getByRole('button', { name: 'Add Domain' })).toBeVisible();

        const rejected: string[] = [];
        page.on('response', response => {
            if (response.status() === 401) {
                rejected.push(response.url());
            }
        });

        await expireTheToken(page);
        await page.getByRole('link', { name: 'Links' }).click();

        await page.waitForURL('**/login');
        await expect(page.getByText(expiredNotice)).toBeVisible();
        expect(rejected).toEqual([]);
    });

    test('opens the page asked for after signing in again, also after reloading the sign in page', async ({ page }) => {
        await page.goto('/domains');
        await expect(page.getByRole('button', { name: 'Add Domain' })).toBeVisible();

        // No page of the menu has a query string: the router is asked for one through the address bar
        await expireTheToken(page);
        await page.goto('/links?from=e2e');
        await page.waitForURL('**/login');

        // The notice and the page asked for are kept
        await page.reload();
        await expect(page.getByText(expiredNotice)).toBeVisible();
        await page.locator('#identifier').fill(settings.username);
        await page.locator('#password').fill(settings.password);
        await page.getByRole('button', { name: 'Sign In' }).click();

        await page.waitForURL('**/links?from=e2e');
    });
});
