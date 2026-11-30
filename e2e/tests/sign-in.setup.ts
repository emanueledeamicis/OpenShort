import { expect, test as setup } from '@playwright/test';
import { settings } from '../support/settings';

setup('sign in to the dashboard', async ({ page }) => {
    await page.goto('/login');

    const setAdminPassword = page.getByRole('button', { name: 'Set Admin Password' });
    const signIn = page.getByRole('button', { name: 'Sign In' });
    await expect(setAdminPassword.or(signIn)).toBeVisible();

    if (await setAdminPassword.isVisible()) {
        // A new instance asks for the admin password, and opens the dashboard with it
        await page.locator('#password').fill(settings.password);
        await page.locator('#confirmPassword').fill(settings.password);
        await setAdminPassword.click();
    } else {
        await page.locator('#identifier').fill(settings.username);
        await page.locator('#password').fill(settings.password);
        await signIn.click();
    }

    await page.waitForURL('**/dashboard');

    await page.context().storageState({ path: settings.sessionFile });
});
