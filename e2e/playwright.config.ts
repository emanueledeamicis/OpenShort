import { defineConfig, devices } from '@playwright/test';
import { settings } from './support/settings';

export default defineConfig({
    testDir: './tests',
    globalSetup: './support/global-setup.ts',
    // Every test uses domains of its own, so they can run side by side against one instance
    fullyParallel: true,
    workers: process.env.CI ? 2 : 4,
    forbidOnly: !!process.env.CI,
    // In CI a failed test is tried once more, so that one slow moment does not stop a release
    retries: process.env.CI ? 1 : 0,
    reporter: process.env.CI ? [['list'], ['github']] : 'list',
    timeout: 60_000,
    // The dashboard and the instance share one computer with the browsers: leave them time when it is busy
    expect: { timeout: 15_000 },
    use: {
        baseURL: settings.dashboardUrl,
        trace: 'retain-on-failure'
    },
    projects: [
        // Sets the admin password of a new instance, signs in and keeps the session for the tests
        { name: 'sign in', testMatch: /sign-in\.setup\.ts/ },
        {
            name: 'chromium',
            use: { ...devices['Desktop Chrome'], storageState: settings.sessionFile },
            dependencies: ['sign in']
        }
    ]
});
