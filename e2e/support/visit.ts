import http from 'node:http';
import https from 'node:https';
import { Page } from '@playwright/test';
import { settings } from './settings';

export interface Visit {
    // The status of the first answer: the redirect, or the page shown when there is none
    status: number;
    // Where the browser is at the end
    url: string;
}

// Opens an address in the browser, as a visitor who clicks a short link
export async function visit(page: Page, url: string): Promise<Visit> {
    const last = (await page.goto(url))!;

    let first = last.request();
    while (first.redirectedFrom()) {
        first = first.redirectedFrom()!;
    }

    return { status: (await first.response())!.status(), url: page.url() };
}

export interface Answer {
    status: number;
    location: string | undefined;
}

// Asks for a short link without a browser, with the host written exactly as given: a browser always
// sends it in lower case. The redirect is not followed
export function ask(host: string, slug: string): Promise<Answer> {
    const url = new URL(settings.shortUrl(host.toLowerCase(), slug));
    const port = url.port ? `:${url.port}` : '';

    return new Promise((resolve, reject) => {
        const request = (url.protocol === 'https:' ? https : http).request({
            // Outside a browser a name under .localhost may not resolve
            host: url.hostname.endsWith('.localhost') ? '127.0.0.1' : url.hostname,
            servername: url.hostname,
            port: url.port || undefined,
            path: url.pathname,
            setHost: false,
            headers: { Host: host + port }
        }, response => {
            response.resume();
            resolve({ status: response.statusCode!, location: response.headers.location });
        });

        request.once('error', reject);
        request.end();
    });
}
