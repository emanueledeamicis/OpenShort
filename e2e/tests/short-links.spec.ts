import { expect, test } from '@playwright/test';
import { addDomain, clickCount, createLink, deactivateDomain, deactivateLink, sendMissingLinksTo } from '../support/dashboard';
import { settings } from '../support/settings';
import { ask, visit } from '../support/visit';

// Each test adds a domain and its links in the dashboard, then opens the short links as a visitor does:
// the browser resolves the name and sends the request, and the test looks at where it arrives
//
// A link visited more than once in a test is temporary: a browser keeps a 301 and does not ask again,
// so it would not see the link turned off, and its visits after the first would not be counted

test('a temporary link sends the visitor to its destination with a 302', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('temporary'));
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('temporary'), slug: 'go', redirect: 302 });

    const arrival = await visit(page, settings.shortUrl(host, slug));

    expect(arrival.status).toBe(302);
    expect(arrival.url).toBe(settings.landingUrl('temporary'));
    await expect(page.getByRole('heading', { name: 'Landed' })).toBeVisible();
});

test('a permanent link sends the visitor to its destination with a 301', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('permanent'));
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('permanent'), slug: 'go', redirect: 301 });

    const arrival = await visit(page, settings.shortUrl(host, slug));

    expect(arrival.status).toBe(301);
    expect(arrival.url).toBe(settings.landingUrl('permanent'));
});

test('a link without a slug gets one, and it works', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('generated'));
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('generated'), redirect: 302 });

    expect(slug).not.toBe('');
    expect((await visit(page, settings.shortUrl(host, slug))).url).toBe(settings.landingUrl('generated'));
});

test('a link is found whatever the case of its host and slug', async ({ page }) => {
    const typed = settings.newHost('Mixed-Case').toUpperCase();
    const host = await addDomain(page, typed);
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('case'), slug: 'MixedCase', redirect: 302 });

    expect(host).toBe(typed.toLowerCase());
    expect(slug).toBe('mixedcase');

    for (const asked of ['mixedcase', 'MixedCase', 'MIXEDCASE']) {
        expect((await visit(page, settings.shortUrl(host, asked))).url, `/${asked}`).toBe(settings.landingUrl('case'));
    }

    // A browser sends the host in lower case whatever is typed: only a request made by hand has it
    // in upper case
    const answer = await ask(typed, 'MixedCase');
    expect(answer.status).toBe(302);
    expect(answer.location).toBe(settings.landingUrl('case'));
});

test('a destination with characters outside ASCII is reached', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('unicode'));
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('città?q=è'), redirect: 302 });

    const arrival = await visit(page, settings.shortUrl(host, slug));

    expect(arrival.status).toBe(302);
    expect(arrival.url).toBe(settings.landingUrl('citt%C3%A0?q=%C3%A8'));
});

test('a link on a domain with characters outside ASCII is found', async ({ page }) => {
    const typed = settings.newHost('münchen');
    const host = await addDomain(page, typed);
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('idn'), slug: 'go', redirect: 302 });

    // OP-92: the host is stored in one form and the request is looked up in the other, so the link is
    // not found. Remove this line with the fix: the test fails as soon as the link is found
    test.fail();

    const arrival = await visit(page, settings.shortUrl(typed, slug));

    expect(arrival.status).toBe(302);
    expect(arrival.url).toBe(settings.landingUrl('idn'));
});

test('a link that was turned off shows the page for missing links', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('link-off'));
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('link-off'), slug: 'go', redirect: 302 });
    expect((await visit(page, settings.shortUrl(host, slug))).url).toBe(settings.landingUrl('link-off'));

    await deactivateLink(page, host, slug);
    const arrival = await visit(page, settings.shortUrl(host, slug));

    expect(arrival.status).toBe(404);
    await expect(page.getByRole('heading', { name: 'This short link is not available.' })).toBeVisible();
});

test('the links of a domain that was turned off show the page for missing links', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('domain-off'));
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('domain-off'), slug: 'go', redirect: 302 });
    expect((await visit(page, settings.shortUrl(host, slug))).url).toBe(settings.landingUrl('domain-off'));

    await deactivateDomain(page, host);
    const arrival = await visit(page, settings.shortUrl(host, slug));

    expect(arrival.status).toBe(404);
    await expect(page.getByRole('heading', { name: 'This short link is not available.' })).toBeVisible();
});

test('a link that does not exist shows the page for missing links, with the address asked for', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('missing'));

    const arrival = await visit(page, settings.shortUrl(host, 'nothing-here'));

    expect(arrival.status).toBe(404);
    await expect(page.getByRole('heading', { name: 'This short link is not available.' })).toBeVisible();
    await expect(page.getByText(`Requested link: ${host}/nothing-here`)).toBeVisible();
});

test('a domain can send missing links to an address of its own', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('custom-404'));
    await sendMissingLinksTo(page, host, settings.landingUrl('not-found'));

    const arrival = await visit(page, settings.shortUrl(host, 'nothing-here'));

    expect(arrival.status).toBe(302);
    expect(arrival.url).toBe(settings.landingUrl('not-found'));
});

test('a host that is not a domain of the instance shows the page for missing links', async ({ page }) => {
    const arrival = await visit(page, settings.shortUrl(settings.newHost('unknown'), 'go'));

    expect(arrival.status).toBe(404);
    await expect(page.getByRole('heading', { name: 'This short link is not available.' })).toBeVisible();
});

test('every visit is counted', async ({ page }) => {
    const host = await addDomain(page, settings.newHost('counted'));
    const slug = await createLink(page, { domain: host, destination: settings.landingUrl('counted'), slug: 'go', redirect: 302 });
    expect(await clickCount(page, host, slug)).toBe(0);

    for (let visits = 0; visits < 3; visits++) {
        await visit(page, settings.shortUrl(host, slug));
    }

    await expect.poll(() => clickCount(page, host, slug)).toBe(3);
});
