import { Page } from '@playwright/test';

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
