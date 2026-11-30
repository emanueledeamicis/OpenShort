import path from 'node:path';

// Where the tests run. Without E2E_DASHBOARD_URL they start the image in a container of their own, with
// an empty database. With it they use the instance at that address, which must already be running.
// Give them an instance made for tests: they leave their domains and links in it, and if it has no
// admin password yet they set the one below
const dashboardUrl = process.env.E2E_DASHBOARD_URL;

// Names under .localhost reach this computer from a browser, without any setup. Another suffix is for
// an instance on a real domain: every name the tests make under it must reach that instance
const domainSuffix = process.env.E2E_DOMAIN_SUFFIX ?? 'localhost';

// The ports of this computer the container of the tests is reached on
const shortLinksPort = 18080;
const dashboardPort = 18081;

// Where the short links of a host are served: {host} is replaced by the host
const shortUrlPattern = process.env.E2E_SHORT_URL ?? `http://{host}:${shortLinksPort}`;

const landingPort = Number(process.env.E2E_LANDING_PORT ?? 18090);

export const settings = {
    startsContainer: !dashboardUrl,
    image: process.env.E2E_IMAGE ?? 'openshort-e2e:local',
    container: 'openshort-e2e',
    shortLinksPort,
    dashboardPort,
    dashboardUrl: dashboardUrl ?? `http://localhost:${dashboardPort}`,
    username: process.env.E2E_USERNAME ?? 'admin',
    // The default is the password given to the container the tests start: it protects nothing
    password: process.env.E2E_PASSWORD ?? 'E2e-test-pw-1',
    sessionFile: path.join(__dirname, '..', '.auth', 'session.json'),
    // What the container wrote, saved when the run ends
    instanceLog: path.join(__dirname, '..', 'test-results', 'openshort.log'),
    landingPort,

    // A host no other test uses, so that the tests can run side by side and more than once
    newHost(label: string): string {
        const unique = Date.now().toString(36) + Math.floor(Math.random() * 1296).toString(36);
        return `${label}-${unique}.${domainSuffix}`;
    },

    shortUrl(host: string, slug: string): string {
        return `${shortUrlPattern.replace('{host}', host)}/${slug}`;
    },

    // A page of the local server the short links of the tests point to
    landingUrl(page: string): string {
        return `http://localhost:${landingPort}/${page}`;
    }
};
