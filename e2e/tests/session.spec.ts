import { expect, Page, test } from '@playwright/test';

const expiredNotice = 'Session expired. Please sign in again.';

function tokenExpiringAt(seconds: number): string {
    const payload = Buffer.from(JSON.stringify({ exp: seconds, nameid: 'admin-id' })).toString('base64url');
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

    // The first tab finds out at its next call
    await page.getByRole('link', { name: 'Links' }).click();

    await page.waitForURL('**/login');
    await expect(page.getByRole('button', { name: 'Sign In' })).toBeVisible();
    await expect(page.getByText(expiredNotice)).toBeHidden();
});
