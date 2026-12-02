import fs from 'node:fs';
import { expect, Locator, Page } from '@playwright/test';
import { settings } from './settings';

// What a person does in the dashboard, so that the tests read as what they check

export async function addDomain(page: Page, typed: string): Promise<string> {
    await page.goto('/domains');
    await page.getByRole('button', { name: 'Add Domain' }).click();

    const dialog = page.getByRole('dialog', { name: 'Add New Domain' });
    await dialog.locator('#host').fill(typed);

    const added = page.waitForResponse(response => response.url().endsWith('/api/domains') && response.request().method() === 'POST');
    await dialog.getByRole('button', { name: 'Add', exact: true }).click();
    const response = await added;
    expect(response.status(), `adding the domain ${typed}`).toBe(201);
    await expect(dialog).toBeHidden();

    // The host as it was stored
    return (await response.json()).host;
}

export interface NewLink {
    domain: string;
    destination: string;
    slug?: string;
    redirect: 301 | 302;
}

export async function createLink(page: Page, link: NewLink): Promise<string> {
    await page.goto('/links');
    await page.getByRole('button', { name: 'New Link' }).click();

    const dialog = page.getByRole('dialog', { name: 'Create New Link' });
    await dialog.locator('#destinationUrl').fill(link.destination);

    await dialog.locator('p-select[formcontrolname="domain"]').click();
    await page.getByRole('option', { name: link.domain, exact: true }).click();

    if (link.slug) {
        await dialog.locator('#slug').fill(link.slug);
    }

    await dialog.locator('p-select[formcontrolname="redirectType"]').click();
    await page.getByRole('option', { name: link.redirect === 301 ? 'Permanent (301)' : 'Temporary (302)' }).click();

    const created = page.waitForResponse(response => response.url().endsWith('/api/links') && response.request().method() === 'POST');
    await dialog.getByRole('button', { name: 'Create', exact: true }).click();
    const response = await created;
    expect(response.status(), `creating the link to ${link.destination}`).toBe(201);
    await expect(dialog).toBeHidden();

    // The slug as it was stored: the one typed, in lower case, or the generated one
    return (await response.json()).slug;
}

function row(page: Page, text: string): Locator {
    return page.getByRole('row').filter({ hasText: text });
}

export async function deactivateLink(page: Page, domain: string, slug: string): Promise<void> {
    await page.goto('/links');

    const link = row(page, `${domain}/${slug}`);
    await link.getByRole('button', { name: 'Deactivate', exact: true }).click();
    await page.getByRole('dialog', { name: 'Confirm Status Change' }).getByRole('button', { name: 'Deactivate' }).click();
    await expect(link).toContainText('Inactive');
}

async function openDomainSettings(page: Page, host: string): Promise<Locator> {
    await page.goto('/domains');
    await row(page, host).getByRole('button', { name: 'Settings', exact: true }).click();

    return page.getByRole('dialog', { name: 'Domain Settings' });
}

export async function deactivateDomain(page: Page, host: string): Promise<void> {
    const dialog = await openDomainSettings(page, host);
    await dialog.getByRole('checkbox').uncheck();
    await dialog.getByRole('button', { name: 'Save settings' }).click();
    await page.getByRole('dialog', { name: 'Deactivate Domain' }).getByRole('button', { name: 'Deactivate' }).click();

    await expect(dialog).toBeHidden();
    await expect(row(page, host)).toContainText('Inactive');
}

export async function sendMissingLinksTo(page: Page, host: string, url: string): Promise<void> {
    const dialog = await openDomainSettings(page, host);
    await dialog.getByRole('radio', { name: /Redirect to custom URL/ }).check();
    await dialog.locator('input[formcontrolname="notFoundRedirectUrl"]').fill(url);
    await dialog.getByRole('button', { name: 'Save settings' }).click();

    await expect(dialog).toBeHidden();
    await expect(row(page, host)).toContainText('Custom URL redirect');
}

// The number of visits counted for a link. No screen shows it yet, so it is read from the API with the
// session of the dashboard
export async function clickCount(page: Page, domain: string, slug: string): Promise<number> {
    const session: { origins: { localStorage: { name: string; value: string }[] }[] } = JSON.parse(fs.readFileSync(settings.sessionFile, 'utf8'));
    const token = session.origins.flatMap(origin => origin.localStorage).find(item => item.name === 'auth_token')!.value;

    const response = await page.request.get(`${settings.dashboardUrl}/api/links`, { headers: { Authorization: `Bearer ${token}` } });
    expect(response.status(), 'listing the links').toBe(200);
    const links: { domain: string; slug: string; clickCount: number }[] = await response.json();

    return links.find(link => link.domain === domain && link.slug === slug)!.clickCount;
}
